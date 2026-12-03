<?php
// Dayvu: trial and licence check. Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
//
// The app sends (CalendarWidget/Licensing.cs): a one-way hash of the PC's Windows machine ID,
// its version and, once the user has entered one, the licence key. Nothing else, and nothing
// that the usage statistics send. The answer says when this PC's trial started and ends and
// whether the key is good, signed so that it cannot be edited on the PC.
//   {"m": "<64 hex>", "v": "1.8.0"}                         trial dates (the first call starts the trial)
//   {"m": ..., "v": ..., "key": "...", "act": "activate"}  use this key on this PC
//   {"m": ..., "v": ..., "key": "..."}                     daily re-check
//   {"m": ..., "v": ..., "key": "...", "act": "release"}   stop using the key on this PC
declare(strict_types=1);

require __DIR__ . '/lib.php';

header('Cache-Control: no-store');
header('X-Content-Type-Options: nosniff');
header('Content-Type: application/json');

if ($_SERVER['REQUEST_METHOD'] !== 'POST') { http_response_code(405); exit; }

$raw = file_get_contents('php://input', false, null, 0, 2048);
$d = json_decode($raw === false ? '' : $raw, true);
if (!is_array($d)) { http_response_code(400); exit; }

$str = fn(string $k, string $re): ?string =>
    isset($d[$k]) && is_string($d[$k]) && preg_match($re, $d[$k]) ? $d[$k] : null;

$machine = $str('m', '/^[0-9a-f]{64}$/');
$version = $str('v', '/^\d{1,3}\.\d{1,3}\.\d{1,4}$/');
$key     = $str('key', '/^[A-Za-z0-9_\-]{8,128}$/');
$act     = $str('act', '/^(activate|release)$/');
if ($machine === null || (isset($d['key']) && $key === null)) { http_response_code(400); exit; }

try {
    $cfg = lic_config();
    $db = lic_db($cfg);
    if (!lic_allow($db, $cfg)) { http_response_code(429); exit; }

    // the trial: the first call from a PC starts it, every later one gets the same dates
    $db->prepare('INSERT INTO lic_trials (machine, first_day, version, last_seen) VALUES (?, UTC_DATE(), ?, UTC_DATE())
                  ON DUPLICATE KEY UPDATE last_seen = UTC_DATE()')->execute([$machine, $version]);
    $q = $db->prepare('SELECT first_day FROM lic_trials WHERE machine = ?');
    $q->execute([$machine]);
    $start = (string)$q->fetchColumn();
    $days = (int)$cfg['trial_days'];

    $payload = [
        'm'           => $machine,
        'now'         => time(),
        'mode'        => ($cfg['mode'] ?? 'trial') === 'free' ? 'free' : 'trial',
        'trial_start' => $start,
        'trial_end'   => gmdate('Y-m-d', strtotime("$start +$days days")),
        'lic'         => null,
    ];

    if ($key !== null) {
        // what the app typed identifies the answer for the app; the PCs in use are counted
        // under the key's canonical spelling, so "abc" and "ABC" are one key
        $lic = provider_check($cfg, $db, $key);
        if ($lic === null) { http_response_code(503); exit; }   // could not find out: the app keeps what it knew
        $kh = hash('sha256', $lic['canon']);
        unset($lic['canon']);
        $mine = $db->prepare('SELECT 1 FROM lic_activations WHERE key_hash = ? AND machine = ?');
        $mine->execute([$kh, $machine]);
        $active = (bool)$mine->fetchColumn();

        if ($act === 'release') {
            $db->prepare('DELETE FROM lic_activations WHERE key_hash = ? AND machine = ?')->execute([$kh, $machine]);
            $lic = ['status' => 'released', 'plan' => null, 'until' => null];
        } elseif ($lic['status'] === 'active') {
            if (!$active && $act === 'activate') {
                $n = $db->prepare('SELECT COUNT(*) FROM lic_activations WHERE key_hash = ?');
                $n->execute([$kh]);
                if ((int)$n->fetchColumn() >= (int)$cfg['max_machines'])
                    $lic = ['status' => 'limit', 'plan' => $lic['plan'], 'until' => null];
                else {
                    $db->prepare('INSERT INTO lic_activations (key_hash, machine, created, last_seen)
                                  VALUES (?, ?, UTC_TIMESTAMP(), UTC_TIMESTAMP())')->execute([$kh, $machine]);
                    $active = true;
                }
            }
            if ($lic['status'] === 'active' && !$active)
                $lic = ['status' => 'released', 'plan' => null, 'until' => null];   // good key, not in use on this PC
            elseif ($lic['status'] === 'active')
                $db->prepare('UPDATE lic_activations SET last_seen = UTC_TIMESTAMP() WHERE key_hash = ? AND machine = ?')
                   ->execute([$kh, $machine]);
        }
        $payload['lic'] = $lic + ['kh' => substr(hash('sha256', $key), 0, 16)];
    }

    echo lic_signed($payload, $cfg);

    // the app has its answer; the first request of the day also runs the daily check against
    // the payment provider (keys.php), which needs no scheduled job this way
    if (($cfg['provider'] ?? '') === 'own') {
        require_once __DIR__ . '/keys.php';
        if (keys_daily_due()) {
            if (function_exists('litespeed_finish_request')) litespeed_finish_request();
            elseif (function_exists('fastcgi_finish_request')) fastcgi_finish_request();
            else flush();
            foreach (keys_reconcile($cfg, $db) as $line)
                keys_note('daily', 'check', $line);
        }
    }
} catch (Throwable $e) {
    http_response_code(500);   // no details to the caller
}
