<?php
// Copy to the folder ABOVE the web root as licensing-config.php (never inside public_html, never in git).
return [
    'db_host'  => 'localhost',
    'db_name'  => 'uXXXX_dayvu',
    'db_user'  => 'uXXXX_dayvu',
    'db_pass'  => 'set on the server only',
    'salt'     => 'random 32+ chars, set on the server only',    // rate-limit hashing
    'per_ip_per_day' => 100,

    // answers are signed with this key (ECDSA P-256, PEM, chmod 600, above the web root); the app
    // carries the matching public key. Make it once:
    //   openssl ecparam -name prime256v1 -genkey -noout -out licensing-key.pem
    //   openssl ec -in licensing-key.pem -pubout -outform DER | base64 -w0     (goes into Licensing.cs)
    'signing_key' => __DIR__ . '/licensing-key.pem',

    // 'trial': the trial counts down. 'free': every copy is told it needs no licence (the
    // switch for "payments are not open yet" and for "something is broken, let everyone in").
    'mode'       => 'free',
    'trial_days' => 30,

    // PCs one licence key may be used on at a time
    'max_machines' => 3,

    // where licence keys are checked: 'none' (no key is valid), 'test' (the keys below), or a
    // payment provider's adapter added in public_html/license/lib.php (provider_check)
    'provider'  => 'none',
    'test_keys' => [
        // 'DAYVU-TEST-0000' => ['plan' => 'annual', 'until' => '2027-12-31'],   // plan: monthly | annual | lifetime
    ],
];
