<?php
// Dayvu: receives anonymous usage statistics. Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
// Accepts only the fields listed in CalendarWidget/Telemetry.cs (and the uninstaller's reason ticks), each strictly
// validated; anything else is dropped. Stores no IP address.
declare(strict_types=1);

header('Access-Control-Allow-Origin: https://dayvu.app');   // the uninstall feedback page
header('Access-Control-Allow-Methods: POST, OPTIONS');
header('Access-Control-Allow-Headers: Content-Type');
header('Cache-Control: no-store');
header('X-Content-Type-Options: nosniff');

if ($_SERVER['REQUEST_METHOD'] === 'OPTIONS') { http_response_code(204); exit; }
if ($_SERVER['REQUEST_METHOD'] !== 'POST') { http_response_code(405); exit; }

$raw = file_get_contents('php://input', false, null, 0, 4096);
$d = json_decode($raw === false ? '' : $raw, true);
if (!is_array($d)) { http_response_code(400); exit; }

$cfg = require dirname(__DIR__) . '/telemetry-config.php';

function pick(array $d, string $k, string $re): ?string {
    if (!isset($d[$k]) || !is_scalar($d[$k])) return null;
    $v = (string)$d[$k];
    return preg_match($re, $v) ? $v : null;
}
function flag(array $d, string $k): ?int { return isset($d[$k]) && is_bool($d[$k]) ? (int)$d[$k] : null; }
function num(array $d, string $k, int $lo, int $hi): ?int {
    return isset($d[$k]) && is_int($d[$k]) && $d[$k] >= $lo && $d[$k] <= $hi ? $d[$k] : null;
}

$kind = pick($d, 'e', '/^(ping|error|optout|uninstall)$/');
if ($kind === null) { http_response_code(400); exit; }

$row = [
    'kind'       => $kind,
    'install_id' => in_array($kind, ['ping', 'error'], true) ? pick($d, 'id', '/^[0-9a-f]{32}$/') : null,
    'version'    => pick($d, 'v', '/^\d{1,3}\.\d{1,3}\.\d{1,4}$/'),
    'os'         => pick($d, 'os', '/^(10|11|other)$/'),
    'build'      => num($d, 'build', 0, 99999),
    'region'     => pick($d, 'region', '/^[A-Z]{2}$/'),
    'mode'       => pick($d, 'mode', '/^(widget|wallpaper|interactive)$/'),
    'transp'     => pick($d, 'transp', '/^(0|1-25|26-50|51-95)$/'),
    'bar'        => flag($d, 'bar'),
    'mon'        => num($d, 'mon', 1, 9),
    'scale'      => num($d, 'scale', 50, 500),
    'autostart'  => flag($d, 'auto'),
    'signed_in'  => flag($d, 'signed'),
    'dark'       => flag($d, 'dark'),
    'news'       => flag($d, 'news'),
    'err_type'   => $kind === 'error' ? pick($d, 'type', '/^[\w.`]{1,80}$/') : null,
    'err_where'  => $kind === 'error' ? pick($d, 'where', '/^[\w.<>`|+\- ]{1,120}$/') : null,
    'reason'     => $kind === 'uninstall' ? pick($d, 'reason', '/^[a-z-]{1,32}(,[a-z-]{1,32}){0,11}$/') : null,
    'used'       => $kind === 'uninstall' ? pick($d, 'used', '/^(0|1-6|7-29|30\+)$/') : null,
    'note'       => null,
];
if ($kind === 'uninstall' && isset($d['note']) && is_string($d['note'])) {
    $note = trim(preg_replace('/[\x00-\x1F\x7F]+/u', ' ', $d['note']) ?? '');
    $row['note'] = $note === '' ? null : mb_substr($note, 0, 500);
}
if (in_array($kind, ['ping', 'error'], true) && $row['install_id'] === null) { http_response_code(400); exit; }

try {
    $db = new PDO("mysql:host={$cfg['db_host']};dbname={$cfg['db_name']};charset=utf8mb4", $cfg['db_user'], $cfg['db_pass'],
        [PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION]);

    // rate limit per sender per day, without storing the address: salted, day-scoped hash
    $today = gmdate('Y-m-d');
    $h = hash('sha256', ($_SERVER['REMOTE_ADDR'] ?? '') . '|' . $today . '|' . $cfg['salt']);
    $db->prepare('INSERT INTO ratelimit (day, h, n) VALUES (?, ?, 1) ON DUPLICATE KEY UPDATE n = n + 1')->execute([$today, $h]);
    $n = $db->prepare('SELECT n FROM ratelimit WHERE day = ? AND h = ?');
    $n->execute([$today, $h]);
    if ((int)$n->fetchColumn() > (int)$cfg['per_ip_per_day']) { http_response_code(429); exit; }
    if (random_int(1, 100) === 1)
        $db->exec("DELETE FROM ratelimit WHERE day < UTC_DATE() - INTERVAL 1 DAY");

    // one record per install per day: a later ping that day (the app sends one only when its
    // setup changed) replaces the earlier values, so the day shows how the app ended up being used
    if ($kind === 'ping') {
        $dup = $db->prepare("SELECT id FROM events WHERE kind = 'ping' AND install_id = ? AND day = ? LIMIT 1");
        $dup->execute([$row['install_id'], $today]);
        $id = $dup->fetchColumn();
        if ($id) {
            $keep = ['version', 'os', 'build', 'region', 'mode', 'transp', 'bar', 'mon', 'scale', 'autostart', 'signed_in', 'dark', 'news'];
            $sql = 'UPDATE events SET ts = UTC_TIMESTAMP(), ' . implode(', ', array_map(fn($c) => "$c = ?", $keep)) . ' WHERE id = ?';
            $db->prepare($sql)->execute(array_merge(array_map(fn($c) => $row[$c], $keep), [$id]));
            http_response_code(204); exit;
        }
    }

    $cols = array_keys($row);
    $sql = 'INSERT INTO events (day, ts, ' . implode(', ', $cols) . ') VALUES (?, UTC_TIMESTAMP(), '
         . implode(', ', array_fill(0, count($cols), '?')) . ')';
    $db->prepare($sql)->execute(array_merge([$today], array_values($row)));
    http_response_code(204);
} catch (Throwable $e) {
    http_response_code(500);   // no details to the caller
}
