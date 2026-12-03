<?php
// Dayvu: Polar's purchase notifications (polar.sh, API version 2026-10). Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
//
// Settings in the config:  'hooks' => ['polar' => ['secret' => 'whsec_...']]
// In Polar (Settings > Webhooks): URL https://t.dayvu.app/license/hook.php?p=polar, format Raw,
// events order.paid, order.refunded, subscription.revoked.
//
//   order.paid            a one-time purchase (-> lifetime key) or a subscription's first / renewal
//                         payment (-> key good until the paid period ends)
//   subscription.revoked  the subscription is over (cancelled period ran out, or payments failed for good)
//   order.refunded        a one-time purchase got all its money back
// Once a day polar_reconcile() also asks Polar's API for the subscriptions and recent one-time
// orders (needs 'token' => 'polar_oat_...' in the settings, scopes orders:read and
// subscriptions:read), so a notice that never arrived still gets its key.
// The key belongs to the subscription ("sub:<id>") or to the one-time order ("order:<id>"), so
// renewals extend the same key. Polar's own "License Keys" benefit must stay off: we make the keys.
declare(strict_types=1);

if (realpath($_SERVER['SCRIPT_FILENAME'] ?? '') === __FILE__) { http_response_code(404); exit; }

function hook_read(array $settings, string $raw, array $headers): ?array {
    if (!polar_signed($settings, $raw, $headers))
        return null;
    $e = json_decode($raw, true);
    $d = is_array($e) && is_array($e['data'] ?? null) ? $e['data'] : null;
    if ($d === null || !is_string($d['id'] ?? null))
        return [];

    switch ($e['type'] ?? '') {
        case 'order.paid':
            $email = $d['customer']['email'] ?? null;
            $sub = is_array($d['subscription'] ?? null) ? $d['subscription'] : null;
            if ($sub !== null && is_string($sub['id'] ?? null)) {
                $plan = ['month' => 'monthly', 'year' => 'annual'][$sub['recurring_interval'] ?? ''] ?? null;
                $end = strtotime((string)($sub['current_period_end'] ?? ''));
                if ($plan === null || $end === false)
                    return [['type' => 'unreadable']];   // a billing interval we don't sell: looked at by hand
                return [['type' => 'paid', 'ref' => 'sub:' . $sub['id'], 'email' => $email, 'plan' => $plan, 'until' => gmdate('Y-m-d', $end)]];
            }
            if (($d['billing_reason'] ?? '') !== 'purchase')
                return [['type' => 'unreadable']];
            return [['type' => 'paid', 'ref' => 'order:' . $d['id'], 'email' => $email, 'plan' => 'lifetime']];
        case 'subscription.revoked':
            return [['type' => 'ended', 'ref' => 'sub:' . $d['id']]];
        case 'order.refunded':
            // a subscription's refund doesn't end it by itself (subscription.revoked does)
            if (($d['subscription_id'] ?? null) === null && ($d['status'] ?? '') === 'refunded')
                return [['type' => 'refunded', 'ref' => 'order:' . $d['id']]];
            return [];
        default:
            return [];
    }
}

// Standard Webhooks: "v1,<base64 HMAC-SHA256 of id.timestamp.body>", the key being the base64
// part of the whsec_ secret. Secrets Polar made before 8 Sep 2026 use the whole secret string
// as the key instead; both are accepted (they come from the same secret).
function polar_signed(array $settings, string $raw, array $headers): bool {
    $secret = (string)($settings['secret'] ?? '');
    $id = (string)($headers['webhook-id'] ?? '');
    $ts = (string)($headers['webhook-timestamp'] ?? '');
    $given = (string)($headers['webhook-signature'] ?? '');
    if (strlen($secret) < 16 || $id === '' || !ctype_digit($ts) || abs(time() - (int)$ts) > 300)
        return false;
    $keys = [$secret];
    $b64 = base64_decode(preg_replace('/^whsec_/', '', $secret), true);
    if ($b64 !== false && $b64 !== '')
        $keys[] = $b64;
    foreach (explode(' ', $given) as $part) {
        if (strncmp($part, 'v1,', 3) !== 0)
            continue;
        foreach ($keys as $k)
            if (hash_equals(base64_encode(hash_hmac('sha256', "$id.$ts.$raw", $k, true)), substr($part, 3)))
                return true;
    }
    return false;
}

/** What Polar says today, as the same plain events: every subscription, and the one-time orders of the last 35 days. */
function polar_reconcile(array $settings): ?array {
    if (empty($settings['token']))
        return null;
    $events = [];
    $subs = polar_list($settings, '/v1/subscriptions/?sorting=-started_at');
    $orders = polar_list($settings, '/v1/orders/?product_billing_type=one_time&created_after=' . rawurlencode(gmdate('Y-m-d\TH:i:s\Z', time() - 35 * 86400)));
    if ($subs === null || $orders === null)
        return null;   // Polar didn't answer: tomorrow again
    foreach ($subs as $sub) {
        if (!is_string($sub['id'] ?? null))
            continue;
        $status = $sub['status'] ?? '';
        $plan = ['month' => 'monthly', 'year' => 'annual'][$sub['recurring_interval'] ?? ''] ?? null;
        $end = strtotime((string)($sub['current_period_end'] ?? ''));
        if (in_array($status, ['active', 'trialing'], true) && $plan !== null && $end !== false)
            $events[] = ['type' => 'paid', 'ref' => 'sub:' . $sub['id'], 'email' => $sub['customer']['email'] ?? null, 'plan' => $plan, 'until' => gmdate('Y-m-d', $end)];
        elseif (in_array($status, ['canceled', 'unpaid', 'incomplete_expired'], true) && !empty($sub['ended_at']))
            $events[] = ['type' => 'ended', 'ref' => 'sub:' . $sub['id']];
        // past_due, paused: left as they are; the key's own end date decides
    }
    foreach ($orders as $o) {
        if (!is_string($o['id'] ?? null) || ($o['subscription_id'] ?? null) !== null || ($o['billing_reason'] ?? '') !== 'purchase')
            continue;
        if (($o['status'] ?? '') === 'refunded')
            $events[] = ['type' => 'refunded', 'ref' => 'order:' . $o['id']];
        elseif (in_array($o['status'] ?? '', ['paid', 'partially_refunded'], true))
            $events[] = ['type' => 'paid', 'ref' => 'order:' . $o['id'], 'email' => $o['customer']['email'] ?? null, 'plan' => 'lifetime'];
    }
    return $events;
}

/** Every item of a paged Polar list, or null when a request failed. */
function polar_list(array $settings, string $path): ?array {
    $items = [];
    for ($page = 1; $page <= 200; $page++) {
        $ch = curl_init('https://api.polar.sh' . $path . '&limit=100&page=' . $page);
        curl_setopt_array($ch, [CURLOPT_RETURNTRANSFER => true, CURLOPT_TIMEOUT => 20,
            CURLOPT_HTTPHEADER => ['Authorization: Bearer ' . $settings['token'], 'Polar-Version: 2026-10', 'Accept: application/json']]);
        $body = curl_exec($ch);
        $ok = curl_getinfo($ch, CURLINFO_HTTP_CODE) === 200;
        curl_close($ch);
        $j = $ok ? json_decode((string)$body, true) : null;
        if (!is_array($j) || !is_array($j['items'] ?? null))
            return null;
        array_push($items, ...$j['items']);
        if ($page >= (int)($j['pagination']['max_page'] ?? 1))
            break;
    }
    return $items;
}
