<?php
// Dayvu: where a payment provider reports purchases. Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
//
// hook.php?p=<provider>: the provider's file (hooks/<provider>.php) checks that the call
// really comes from the provider and translates it into the plain events of keys.php; the
// rest is the same for every provider. Adding one = one small file + its entry in 'hooks'
// in the config. A provider's file defines:
//   hook_read(array $settings, string $rawBody, array $headers): ?array
//     null = not from the provider (answered 401); [] = nothing for us; otherwise a list of events.
declare(strict_types=1);

require __DIR__ . '/lib.php';
require __DIR__ . '/keys.php';

header('Cache-Control: no-store');
if ($_SERVER['REQUEST_METHOD'] !== 'POST') { http_response_code(405); exit; }

try {
    $cfg = lic_config();
    $p = (string)($_GET['p'] ?? '');
    $file = __DIR__ . '/hooks/' . $p . '.php';
    if (!preg_match('/^[a-z0-9_]{1,16}$/', $p) || !isset($cfg['hooks'][$p]) || !is_file($file)) { http_response_code(404); exit; }
    require $file;

    $raw = (string)file_get_contents('php://input', false, null, 0, 256 * 1024);
    $headers = [];
    foreach ($_SERVER as $k => $v)
        if (strncmp($k, 'HTTP_', 5) === 0)
            $headers[strtolower(str_replace('_', '-', substr($k, 5)))] = $v;
    $events = hook_read($cfg['hooks'][$p], $raw, $headers);
    if ($events === null) { http_response_code(403); exit; }
    $id = preg_replace('/[^\w-]/', '', (string)($headers['webhook-id'] ?? ''));

    $db = lic_db($cfg);
    foreach ($events as $ev) {
        $ev['provider'] = $p;
        $r = keys_apply($cfg, $db, $ev);
        if (!$r['ok']) {
            // asking again would not help (an event that names no buyer, a plan we don't sell,
            // an ending for a purchase we never saw): noted for a look by hand, and accepted, so
            // the provider doesn't switch the endpoint off over it
            keys_note($p, $id, ($ev['type'] ?? '?') . ' not applied: ' . ($r['error'] ?? '?'));
            continue;
        }
        // a new key goes to its buyer; if the mail fails the provider is asked to call again
        // (the same purchase then finds its key and only the mail is retried)
        if (!keys_deliver($cfg, $db, $ev, $r)) {
            keys_note($p, $id, 'key email not sent, asked to be called again');
            http_response_code(503); exit;
        }
    }
    http_response_code(204);
} catch (Throwable $e) {
    http_response_code(500);
}
