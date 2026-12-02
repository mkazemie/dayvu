-- Dayvu anonymous usage statistics (see CalendarWidget/Telemetry.cs for what the app sends).
-- No IP addresses are stored anywhere; ratelimit keeps only a salted hash per day, deleted after 2 days.

CREATE TABLE IF NOT EXISTS events (
  id         BIGINT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY,
  day        DATE         NOT NULL,              -- server date (UTC)
  ts         DATETIME     NOT NULL,
  kind       VARCHAR(12)  NOT NULL,              -- ping | error | optout | uninstall
  install_id CHAR(32)     NULL,                  -- random per install; NULL for optout/uninstall
  version    VARCHAR(16)  NULL,
  os         VARCHAR(8)   NULL,                  -- 10 | 11 | other
  build      INT          NULL,
  region     CHAR(2)      NULL,                  -- Windows region setting
  mode       VARCHAR(12)  NULL,                  -- widget | wallpaper | interactive
  transp     VARCHAR(6)   NULL,                  -- 0 | 1-25 | 26-50 | 51-95
  bar        TINYINT      NULL,
  mon        TINYINT      NULL,
  scale      SMALLINT     NULL,
  autostart  TINYINT      NULL,
  signed_in  TINYINT      NULL,
  dark       TINYINT      NULL,
  news       TINYINT      NULL,                  -- occasional news on/off (1.7+)
  err_type   VARCHAR(80)  NULL,
  err_where  VARCHAR(120) NULL,
  reason     VARCHAR(400) NULL,                  -- uninstaller: ticked reason ids, comma-separated
  used       VARCHAR(8)   NULL,                  -- uninstaller: days installed, 0 | 1-6 | 7-29 | 30+
  note       VARCHAR(500) NULL,                  -- uninstaller, typed by the user on purpose
  KEY k_kind_day (kind, day),
  KEY k_install_day (install_id, day)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS ratelimit (
  day DATE     NOT NULL,
  h   CHAR(64) NOT NULL,                         -- sha256(ip + day + secret salt): not reversible
  n   INT      NOT NULL DEFAULT 0,
  PRIMARY KEY (day, h)
) ENGINE=InnoDB;
