<?php
// Dayvu: shared pieces of the licence endpoint. Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
declare(strict_types=1);

if (realpath($_SERVER['SCRIPT_FILENAME'] ?? '') === __FILE__) { http_response_code(404); exit; }

function lic_config(): array {
    return require dirname(__DIR__, 2) . '/licensing-config.php';
}

function lic_db(array $cfg): PDO {
    return new PDO("mysql:host={$cfg['db_host']};dbname={$cfg['db_name']};charset=utf8mb4", $cfg['db_user'], $cfg['db_pass'],
        [PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION]);
}

/** Counts this request against the sender's daily allowance, without storing the address. False = over the limit. */
function lic_allow(PDO $db, array $cfg, ?int $limit = null, string $what = ''): bool {
    $today = gmdate('Y-m-d');
    $h = hash('sha256', ($_SERVER['REMOTE_ADDR'] ?? '') . '|' . $today . '|' . $cfg['salt'] . $what);   // $what: a separate allowance
    $db->prepare('INSERT INTO lic_ratelimit (day, h, n) VALUES (?, ?, 1) ON DUPLICATE KEY UPDATE n = n + 1')->execute([$today, $h]);
    $n = $db->prepare('SELECT n FROM lic_ratelimit WHERE day = ? AND h = ?');
    $n->execute([$today, $h]);
    if (random_int(1, 100) === 1)
        $db->exec('DELETE FROM lic_ratelimit WHERE day < UTC_DATE() - INTERVAL 1 DAY');
    return (int)$n->fetchColumn() <= ($limit ?? (int)$cfg['per_ip_per_day']);
}

/** The answer the app accepts: the payload as sent, and its signature (ECDSA P-256 / SHA-256, DER). */
function lic_signed(array $payload, array $cfg): string {
    $json = json_encode($payload, JSON_UNESCAPED_SLASHES);
    $key = openssl_pkey_get_private((string)file_get_contents($cfg['signing_key']));
    if ($key === false || !openssl_sign($json, $sig, $key, OPENSSL_ALGO_SHA256))
        throw new RuntimeException('signing failed');
    return json_encode(['t' => base64_encode($json), 's' => base64_encode($sig)]);
}

/**
 * Whether $key is good, wherever keys come from. Returns
 *   ['status' => 'active' | 'ended' | 'invalid', 'plan' => 'monthly' | 'annual' | 'lifetime' | null,
 *    'until' => 'YYYY-MM-DD' | null, 'canon' => the key in its one canonical spelling]
 * or null when that could not be found out (the app then keeps what it last knew).
 * The app never talks to a payment provider, only to this server, so who takes the payments
 * can change without a new release.
 */
function provider_check(array $cfg, PDO $db, string $key): ?array {
    $no = ['status' => 'invalid', 'plan' => null, 'until' => null, 'canon' => $key];
    switch ($cfg['provider'] ?? 'none') {
        case 'test':
            $k = $cfg['test_keys'][$key] ?? null;
            if (!is_array($k))
                return $no;
            $until = $k['until'] ?? null;
            $ended = $until !== null && $until < gmdate('Y-m-d');
            return ['status' => $ended ? 'ended' : 'active', 'plan' => $k['plan'] ?? null, 'until' => $until, 'canon' => $key];
        case 'own':
            require_once __DIR__ . '/keys.php';
            return keys_check($cfg, $db, $key) ?? $no;
        default:
            return $no;
    }
}
