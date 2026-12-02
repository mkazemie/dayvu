<?php
// Dayvu: summary of the anonymous usage statistics for the private stats page (fetched daily by
// .github/scripts/stats-dashboard.mjs with a bearer token). Copyright (C) 2026 Mahdi Kazemiesfahani. PolyForm-Shield-1.0.0.
declare(strict_types=1);

header('Content-Type: application/json');
header('Cache-Control: no-store');

$cfg = require dirname(__DIR__) . '/telemetry-config.php';
$auth = $_SERVER['HTTP_AUTHORIZATION'] ?? $_SERVER['REDIRECT_HTTP_AUTHORIZATION'] ?? '';
if (!hash_equals('Bearer ' . $cfg['token'], $auth)) { http_response_code(401); echo '{}'; exit; }

try {
    $db = new PDO("mysql:host={$cfg['db_host']};dbname={$cfg['db_name']};charset=utf8mb4", $cfg['db_user'], $cfg['db_pass'],
        [PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION, PDO::ATTR_DEFAULT_FETCH_MODE => PDO::FETCH_ASSOC]);
    $q = fn(string $sql) => $db->query($sql)->fetchAll();
    $one = fn(string $sql) => (int)$db->query($sql)->fetchColumn();

    // each install's first ping day
    $db->exec("CREATE TEMPORARY TABLE firsts AS
               SELECT install_id, MIN(day) AS f FROM events WHERE kind = 'ping' GROUP BY install_id");

    $out = [];
    $out['generated'] = gmdate('c');
    $out['totals'] = [
        'installs_ever' => $one("SELECT COUNT(*) FROM firsts"),
        'active_1d'     => $one("SELECT COUNT(DISTINCT install_id) FROM events WHERE kind='ping' AND day = UTC_DATE() - INTERVAL 1 DAY"),
        'active_7d'     => $one("SELECT COUNT(DISTINCT install_id) FROM events WHERE kind='ping' AND day >= UTC_DATE() - INTERVAL 7 DAY"),
        'active_30d'    => $one("SELECT COUNT(DISTINCT install_id) FROM events WHERE kind='ping' AND day >= UTC_DATE() - INTERVAL 30 DAY"),
        'optouts_ever'  => $one("SELECT COUNT(*) FROM events WHERE kind='optout'"),
    ];

    // per day, last 90 days: active installs, new installs, opt-outs, errors
    $out['daily'] = $q("
        SELECT d.day,
          (SELECT COUNT(DISTINCT install_id) FROM events WHERE kind='ping' AND day = d.day) AS active,
          (SELECT COUNT(*) FROM firsts WHERE f = d.day) AS new_installs,
          (SELECT COUNT(*) FROM events WHERE kind='optout' AND day = d.day) AS optouts,
          (SELECT COUNT(*) FROM events WHERE kind='error' AND day = d.day) AS errors
        FROM (SELECT DISTINCT day FROM events WHERE day >= UTC_DATE() - INTERVAL 90 DAY) d
        ORDER BY d.day");

    // retention by week of first use: share still pinging a week later (days 7-13) and a month later (28-34);
    // null until the cohort is old enough to tell
    $out['retention'] = $q("
        SELECT DATE_FORMAT(MIN(fi.f), '%Y-%m-%d') AS week_start, COUNT(*) AS size,
          CASE WHEN MAX(fi.f) <= UTC_DATE() - INTERVAL 14 DAY THEN SUM(EXISTS(SELECT 1 FROM events e WHERE e.kind='ping'
               AND e.install_id = fi.install_id AND e.day BETWEEN fi.f + INTERVAL 7 DAY AND fi.f + INTERVAL 13 DAY)) END AS week1,
          CASE WHEN MAX(fi.f) <= UTC_DATE() - INTERVAL 35 DAY THEN SUM(EXISTS(SELECT 1 FROM events e WHERE e.kind='ping'
               AND e.install_id = fi.install_id AND e.day BETWEEN fi.f + INTERVAL 28 DAY AND fi.f + INTERVAL 34 DAY)) END AS month1
        FROM firsts fi WHERE fi.f >= UTC_DATE() - INTERVAL 120 DAY
        GROUP BY YEARWEEK(fi.f, 3) ORDER BY week_start");

    // how active installs are set up: each install's latest ping in the last 7 days
    $latest = $q("
        SELECT e.version, e.os, e.region, e.mode, e.transp, e.bar, e.mon, e.scale, e.autostart, e.signed_in, e.dark, e.news
        FROM events e JOIN (SELECT MAX(id) AS mid FROM events WHERE kind='ping' AND day >= UTC_DATE() - INTERVAL 7 DAY
                            GROUP BY install_id) l ON e.id = l.mid");
    $setup = [];
    foreach (['version', 'os', 'region', 'mode', 'transp', 'bar', 'mon', 'scale', 'autostart', 'signed_in', 'dark', 'news'] as $k) {
        $counts = [];
        foreach ($latest as $r) { $v = $r[$k] ?? 'unknown'; $counts[(string)$v] = ($counts[(string)$v] ?? 0) + 1; }
        arsort($counts);
        $setup[$k] = $counts;
    }
    $out['setup_7d'] = $setup;

    // errors, last 30 days: what breaks, where, in which version, for how many installs
    $out['errors_30d'] = $q("
        SELECT err_type AS type, err_where AS `where`, version, COUNT(*) AS reports, COUNT(DISTINCT install_id) AS installs,
               MAX(day) AS last_seen
        FROM events WHERE kind='error' AND day >= UTC_DATE() - INTERVAL 30 DAY
        GROUP BY err_type, err_where, version ORDER BY installs DESC, reports DESC LIMIT 50");

    // uninstall feedback, last 90 days. Since 1.7 one row per uninstall with its ticks comma-separated
    // (before: one row per tick), so reasons are counted per tick and answers per row.
    $rows = $q("SELECT reason, used FROM events WHERE kind='uninstall' AND day >= UTC_DATE() - INTERVAL 90 DAY");
    $reasons = []; $used = [];
    foreach ($rows as $r) {
        foreach (array_filter(explode(',', (string)$r['reason'])) as $one) $reasons[$one] = ($reasons[$one] ?? 0) + 1;
        if ($r['used'] !== null) $used[$r['used']] = ($used[$r['used']] ?? 0) + 1;
    }
    arsort($reasons);
    $out['uninstall'] = [
        'answers' => count($rows),
        'reasons' => array_map(fn($k, $n) => ['reason' => (string)$k, 'n' => $n], array_keys($reasons), array_values($reasons)),
        'used'    => $used,
        'notes'   => $q("SELECT day, reason, used, note FROM events WHERE kind='uninstall' AND note IS NOT NULL
                         ORDER BY id DESC LIMIT 50"),
    ];

    echo json_encode($out, JSON_UNESCAPED_SLASHES);
} catch (Throwable $e) {
    http_response_code(500);
    echo '{}';
}
