<?php
// Dayvu: licence keys made on this server. Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
//
// A payment provider (through hook.php) or the author (through admin.php) reports what
// happened to a purchase as one plain event; keys_apply() turns it into a key:
//   ['type' => 'paid',     'provider' =>, 'ref' =>, 'email' =>, 'plan' =>, 'until' =>]   bought or renewed
//   ['type' => 'ended',    'provider' =>, 'ref' =>]                                      cancelled and run out
//   ['type' => 'refunded', 'provider' =>, 'ref' =>]                                      money returned
// 'ref' is the provider's id for the purchase or subscription: the same ref always means the
// same key, so an event that arrives twice changes nothing.
declare(strict_types=1);

if (realpath($_SERVER['SCRIPT_FILENAME'] ?? '') === __FILE__) { http_response_code(404); exit; }

const KEY_PLANS = ['monthly', 'annual', 'lifetime'];
const KEY_ALPHABET = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';   // no 0/O, 1/I: keys get typed by hand

/** DAYVU-XXXXX-XXXXX-XXXXX-XXXXX: 100 random bits. */
function keys_new(): string {
    $groups = [];
    for ($g = 0; $g < 4; $g++) {
        $s = '';
        for ($i = 0; $i < 5; $i++)
            $s .= KEY_ALPHABET[random_int(0, 31)];
        $groups[] = $s;
    }
    return 'DAYVU-' . implode('-', $groups);
}

function keys_canon(string $key): string { return strtoupper(trim($key)); }

function keys_email_hash(array $cfg, string $email): string {
    return hash('sha256', strtolower(trim($email)) . '|' . $cfg['key_secret']);
}

function keys_seal(array $cfg, string $key): string {
    $k = hash('sha256', 'key-store|' . $cfg['key_secret'], true);
    $iv = random_bytes(12);
    $ct = openssl_encrypt($key, 'aes-256-gcm', $k, OPENSSL_RAW_DATA, $iv, $tag);
    return $iv . $tag . $ct;
}

function keys_open(array $cfg, string $sealed): ?string {
    $k = hash('sha256', 'key-store|' . $cfg['key_secret'], true);
    $pt = openssl_decrypt(substr($sealed, 28), 'aes-256-gcm', $k, OPENSSL_RAW_DATA, substr($sealed, 0, 12), substr($sealed, 12, 16));
    return $pt === false ? null : $pt;
}

/** For provider_check: what the table says about $key, or null when there is no such key. */
function keys_check(array $cfg, PDO $db, string $key): ?array {
    $canon = keys_canon($key);
    $q = $db->prepare('SELECT plan, status, until FROM lic_keys WHERE key_hash = ?');
    $q->execute([hash('sha256', $canon)]);
    $r = $q->fetch(PDO::FETCH_ASSOC);
    if (!$r)
        return null;
    $slack = (int)($cfg['renewal_slack_days'] ?? 3);
    $over = $r['until'] !== null && gmdate('Y-m-d', strtotime("{$r['until']} +$slack days")) < gmdate('Y-m-d');
    return ['status' => $r['status'] === 'active' && !$over ? 'active' : 'ended',
            'plan' => $r['plan'], 'until' => $r['until'], 'canon' => $canon];
}

/**
 * Apply one event. Returns ['ok' => bool, 'key' => the key for a 'paid' event, 'new' => it was just made,
 * 'error' => why not]. A new key is the caller's to send (keys_mail).
 */
function keys_apply(array $cfg, PDO $db, array $ev): array {
    $provider = (string)($ev['provider'] ?? '');
    $ref = (string)($ev['ref'] ?? '');
    if (!preg_match('/^[a-z0-9_]{1,16}$/', $provider) || !preg_match('/^[\x21-\x7E]{1,128}$/', $ref))
        return ['ok' => false, 'error' => 'provider or ref'];
    $find = $db->prepare('SELECT id, key_enc FROM lic_keys WHERE provider = ? AND provider_ref = ?');
    $find->execute([$provider, $ref]);
    $row = $find->fetch(PDO::FETCH_ASSOC);

    switch ($ev['type'] ?? '') {
        case 'paid':
            $plan = (string)($ev['plan'] ?? '');
            $until = $ev['until'] ?? null;
            if (!in_array($plan, KEY_PLANS, true))
                return ['ok' => false, 'error' => 'plan'];
            if ($plan === 'lifetime')
                $until = null;
            elseif (!is_string($until) || !preg_match('/^\d{4}-\d{2}-\d{2}$/', $until))
                return ['ok' => false, 'error' => 'until'];
            if ($row) {   // a renewal, or the same purchase reported again
                $db->prepare("UPDATE lic_keys SET status = 'active', plan = ?, until = ?, updated = UTC_TIMESTAMP() WHERE id = ?")
                   ->execute([$plan, $until, $row['id']]);
                return ['ok' => true, 'key' => keys_open($cfg, $row['key_enc']), 'new' => false];
            }
            $email = (string)($ev['email'] ?? '');
            if (!filter_var($email, FILTER_VALIDATE_EMAIL))
                return ['ok' => false, 'error' => 'email'];
            $key = keys_new();
            $db->prepare("INSERT INTO lic_keys (key_hash, key_enc, email_hash, plan, status, until, provider, provider_ref, created, updated)
                          VALUES (?, ?, ?, ?, 'active', ?, ?, ?, UTC_TIMESTAMP(), UTC_TIMESTAMP())")
               ->execute([hash('sha256', $key), keys_seal($cfg, $key), keys_email_hash($cfg, $email), $plan, $until, $provider, $ref]);
            return ['ok' => true, 'key' => $key, 'new' => true];
        case 'ended':
        case 'refunded':
            if (!$row)
                return ['ok' => false, 'error' => 'unknown ref'];
            $db->prepare('UPDATE lic_keys SET status = ?, updated = UTC_TIMESTAMP() WHERE id = ?')->execute([$ev['type'], $row['id']]);
            if ($ev['type'] === 'refunded')   // the PCs using it are let go at once
                $db->prepare('DELETE a FROM lic_activations a JOIN lic_keys k ON k.key_hash = a.key_hash WHERE k.id = ?')->execute([$row['id']]);
            return ['ok' => true];
        default:
            return ['ok' => false, 'error' => 'type'];
    }
}

/**
 * After a 'paid' event was applied: the key goes to its buyer once (when it is new, or when an
 * earlier attempt to send it failed). False = the mail could not be sent although a mailbox is set up.
 */
function keys_deliver(array $cfg, PDO $db, array $ev, array $r): bool {
    if (($ev['type'] ?? '') !== 'paid' || empty($ev['email']) || empty($r['key']))
        return true;
    $q = $db->prepare('SELECT mailed FROM lic_keys WHERE provider = ? AND provider_ref = ?');
    $q->execute([$ev['provider'], $ev['ref']]);
    if ($q->fetchColumn() !== null)
        return true;   // already sent (or no such row)
    if (keys_mail($cfg, (string)$ev['email'], [['key' => $r['key'], 'plan' => $ev['plan']]])) {
        $db->prepare('UPDATE lic_keys SET mailed = UTC_TIMESTAMP() WHERE provider = ? AND provider_ref = ?')->execute([$ev['provider'], $ev['ref']]);
        return true;
    }
    return !is_array($cfg['mail'] ?? null);
}

/**
 * Once a day, compare with what each payment provider says (its <provider>_reconcile in
 * hooks/<provider>.php): a purchase whose notice never arrived gets its key now, an ended
 * subscription is ended here too. Started by the first request of the day (check.php), so it
 * needs no scheduled job. Returns what it did, for the log.
 */
function keys_reconcile(array $cfg, PDO $db): array {
    $did = [];
    foreach (($cfg['hooks'] ?? []) as $p => $settings) {
        $file = __DIR__ . '/hooks/' . $p . '.php';
        if (!preg_match('/^[a-z0-9_]{1,16}$/', (string)$p) || !is_file($file))
            continue;
        require_once $file;
        $fn = $p . '_reconcile';
        $events = function_exists($fn) ? $fn($settings) : null;
        if ($events === null) { $did[] = "$p: no answer"; continue; }
        $made = 0; $failed = 0;
        foreach ($events as $ev) {
            $ev['provider'] = $p;
            $r = keys_apply($cfg, $db, $ev);
            if (!$r['ok']) {
                if (($r['error'] ?? '') !== 'unknown ref') { $failed++; keys_note($p, 'daily-check', ($ev['type'] ?? '?') . ' ' . substr((string)($ev['ref'] ?? ''), 0, 14) . ' not applied: ' . ($r['error'] ?? '?')); }
                continue;
            }
            if (!empty($r['new'])) { $made++; keys_note($p, 'daily-check', 'made the key for ' . substr((string)$ev['ref'], 0, 14) . ' (its notice never arrived)'); }
            if (!keys_deliver($cfg, $db, $ev, $r))
                keys_note($p, 'daily-check', 'key email not sent for ' . substr((string)$ev['ref'], 0, 14));
        }
        $did[] = "$p: " . count($events) . " looked at, $made made, $failed not applied";
    }
    return $did;
}

/** True once per UTC day, for whoever asks first (a file above the web root remembers the day). */
function keys_daily_due(): bool {
    $stamp = dirname(__DIR__, 2) . '/licensing-daily.stamp';
    $today = gmdate('Y-m-d');
    $fp = @fopen($stamp, 'c+');
    if (!$fp || !flock($fp, LOCK_EX | LOCK_NB))
        return false;
    $due = trim((string)stream_get_contents($fp)) !== $today;
    if ($due) { ftruncate($fp, 0); rewind($fp); fwrite($fp, $today); }
    flock($fp, LOCK_UN); fclose($fp);
    return $due;
}

/** One line in licensing-hook.log above the web root: when, who, which event, what happened. No personal data. */
function keys_note(string $provider, string $eventId, string $what): void {
    @file_put_contents(dirname(__DIR__, 2) . '/licensing-hook.log', gmdate('Y-m-d H:i:s') . " $provider $eventId $what\n", FILE_APPEND | LOCK_EX);
}

/** The working keys bought with $email (for "I lost my key"). */
function keys_for_email(array $cfg, PDO $db, string $email): array {
    $q = $db->prepare("SELECT key_enc, plan FROM lic_keys WHERE email_hash = ? AND status = 'active' ORDER BY id");
    $q->execute([keys_email_hash($cfg, $email)]);
    $out = [];
    foreach ($q->fetchAll(PDO::FETCH_ASSOC) as $r)
        if (($k = keys_open($cfg, $r['key_enc'])) !== null)
            $out[] = ['key' => $k, 'plan' => $r['plan']];
    return $out;
}

/** Send the key(s) to their buyer. False = not sent (no mailbox set up, or the mail server refused). */
function keys_mail(array $cfg, string $email, array $keys): bool {
    $m = $cfg['mail'] ?? null;
    if (!is_array($m) || !$keys)
        return false;
    $lines = [];
    foreach ($keys as $k)
        $lines[] = $k['key'] . '   (' . $k['plan'] . ')';
    $body = (count($keys) === 1 ? "Here is your Dayvu licence key:\r\n\r\n    " : "Here are your Dayvu licence keys:\r\n\r\n    ")
          . implode("\r\n    ", $lines)
          . "\r\n\r\nTo use it: open Dayvu's Settings (tray icon), choose \"Enter licence key\" and paste the key."
          . ((int)$cfg['max_machines'] === 1
                ? "\r\nOne key works on one PC. To move it to another PC, choose \"Remove from this PC\" in Settings first."
                : "\r\nOne key works on up to " . (int)$cfg['max_machines'] . " PCs.")
          . "\r\n\r\nQuestions? Just reply to this email.\r\n\r\nDayvu\r\nhttps://dayvu.app/\r\n";
    return smtp_send($m, $email, 'Your Dayvu licence key', $body);
}

/** One plain-text message over SMTP with SSL and a login: all the mailbox needs. */
function smtp_send(array $m, string $to, string $subject, string $body): bool {
    $fp = @stream_socket_client('ssl://' . $m['host'] . ':' . (int)$m['port'], $errno, $errstr, 15);
    if (!$fp)
        return false;
    stream_set_timeout($fp, 15);
    $say = function (?string $line, int $want) use ($fp): bool {
        if ($line !== null)
            fwrite($fp, $line . "\r\n");
        do { $r = fgets($fp, 1024); } while ($r !== false && isset($r[3]) && $r[3] === '-');   // multi-line replies
        return $r !== false && (int)substr($r, 0, 3) === $want;
    };
    $name = preg_replace('/[^\w .-]/', '', (string)($m['from_name'] ?? 'Dayvu'));
    $head = "From: $name <{$m['from']}>\r\nTo: <$to>\r\nSubject: $subject\r\nDate: " . gmdate('D, d M Y H:i:s') . " +0000\r\n"
          . 'Message-ID: <' . bin2hex(random_bytes(12)) . '@' . substr(strrchr($m['from'], '@'), 1) . ">\r\n"
          . "MIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: 8bit\r\n";
    $data = preg_replace('/^\./m', '..', $head . "\r\n" . $body);
    $ok = $say(null, 220) && $say('EHLO ' . ($_SERVER['SERVER_NAME'] ?? 'localhost'), 250)
       && $say('AUTH LOGIN', 334) && $say(base64_encode($m['user']), 334) && $say(base64_encode($m['pass']), 235)
       && $say('MAIL FROM:<' . $m['from'] . '>', 250) && $say('RCPT TO:<' . $to . '>', 250)
       && $say('DATA', 354) && $say($data . "\r\n.", 250);
    $say('QUIT', 221);
    fclose($fp);
    return $ok;
}
