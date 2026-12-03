<?php
// Dayvu: the author's own door to the licence keys (token-protected). Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
//   POST {"do":"event", "event":{...}, "mail":true}   apply one event (see keys.php): give a key by hand, end or refund one
//   POST {"do":"stats"}                                counts, no personal data
declare(strict_types=1);

require __DIR__ . '/lib.php';
require __DIR__ . '/keys.php';

header('Cache-Control: no-store');
header('X-Content-Type-Options: nosniff');
header('Content-Type: application/json');

if ($_SERVER['REQUEST_METHOD'] !== 'POST') { http_response_code(405); exit; }
try {
    $cfg = lic_config();
    $given = $_SERVER['HTTP_AUTHORIZATION'] ?? '';
    $token = (string)($cfg['admin_token'] ?? '');
    if (strlen($token) < 32 || !hash_equals('Bearer ' . $token, $given)) { http_response_code(401); exit; }

    $d = json_decode((string)file_get_contents('php://input', false, null, 0, 4096), true);
    if (!is_array($d)) { http_response_code(400); exit; }
    $db = lic_db($cfg);

    switch ($d['do'] ?? '') {
        case 'event':
            $ev = is_array($d['event'] ?? null) ? $d['event'] : [];
            $r = keys_apply($cfg, $db, $ev);
            if ($r['ok'] && !empty($r['new']) && !empty($d['mail']))
                $r['mailed'] = keys_mail($cfg, (string)$ev['email'], [['key' => $r['key'], 'plan' => $ev['plan']]]);
            echo json_encode($r);
            break;
        case 'stats':
            $out = ['trials' => (int)$db->query('SELECT COUNT(*) FROM lic_trials')->fetchColumn(),
                    'pcs_licensed' => (int)$db->query('SELECT COUNT(*) FROM lic_activations')->fetchColumn(), 'keys' => []];
            foreach ($db->query('SELECT plan, status, COUNT(*) n FROM lic_keys GROUP BY plan, status') as $r)
                $out['keys'][$r['plan'] . ' ' . $r['status']] = (int)$r['n'];
            echo json_encode($out);
            break;
        default:
            http_response_code(400);
    }
} catch (Throwable $e) {
    http_response_code(500);
}
