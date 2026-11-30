<?php
// Copy to the folder ABOVE the web root as telemetry-config.php (never inside public_html, never in git).
return [
    'db_host'  => 'localhost',
    'db_name'  => 'uXXXX_dayvu',
    'db_user'  => 'uXXXX_dayvu',
    'db_pass'  => 'set on the server only',
    'salt'     => 'random 32+ chars, set on the server only',    // rate-limit hashing
    'token'    => 'random 32+ chars, set on the server only',    // stats.php bearer token (GitHub secret TELEMETRY_TOKEN)
    'per_ip_per_day' => 200,
];
