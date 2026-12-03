<?php
// Dayvu: "I lost my key". Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
// POST {"email": "..."}: the working keys bought with that address are sent to it again. The
// answer is the same whether or not the address bought anything, so it tells nobody who did.
declare(strict_types=1);

require __DIR__ . '/lib.php';
require __DIR__ . '/keys.php';

header('Access-Control-Allow-Origin: https://dayvu.app');
header('Access-Control-Allow-Methods: POST, OPTIONS');
header('Access-Control-Allow-Headers: Content-Type');
header('Cache-Control: no-store');
header('X-Content-Type-Options: nosniff');

if ($_SERVER['REQUEST_METHOD'] === 'OPTIONS') { http_response_code(204); exit; }
if ($_SERVER['REQUEST_METHOD'] !== 'POST') { http_response_code(405); exit; }

$d = json_decode((string)file_get_contents('php://input', false, null, 0, 1024), true);
$email = is_array($d) && is_string($d['email'] ?? null) ? trim($d['email']) : '';
if (strlen($email) > 254 || !filter_var($email, FILTER_VALIDATE_EMAIL)) { http_response_code(400); exit; }

try {
    $cfg = lic_config();
    $db = lic_db($cfg);
    if (!lic_allow($db, $cfg, 10, '|lost')) { http_response_code(429); exit; }   // a handful of tries a day per sender
    $keys = keys_for_email($cfg, $db, $email);
    if ($keys)
        keys_mail($cfg, $email, $keys);
    http_response_code(204);
} catch (Throwable $e) {
    http_response_code(500);
}
