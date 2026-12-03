-- Dayvu trial and licence records (see CalendarWidget/Licensing.cs for what the app sends).
-- Separate from the usage statistics: nothing here carries the statistics' install ID, and no
-- IP address is stored (lic_ratelimit keeps only a salted hash per day, deleted after 2 days).

-- one row per PC that ever started a trial: reinstalling does not start a new one
CREATE TABLE IF NOT EXISTS lic_trials (
  machine   CHAR(64)    NOT NULL PRIMARY KEY,   -- one-way hash made by the app from Windows' machine ID
  first_day DATE        NOT NULL,               -- server date (UTC) the trial started
  version   VARCHAR(16) NULL,                   -- app version that started it
  last_seen DATE        NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- which PCs use which licence key (the key itself is never stored, only its hash)
CREATE TABLE IF NOT EXISTS lic_activations (
  key_hash  CHAR(64)    NOT NULL,
  machine   CHAR(64)    NOT NULL,
  created   DATETIME    NOT NULL,
  last_seen DATETIME    NOT NULL,
  PRIMARY KEY (key_hash, machine)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS lic_ratelimit (
  day DATE     NOT NULL,
  h   CHAR(64) NOT NULL,                        -- sha256(ip + day + secret salt): not reversible
  n   INT      NOT NULL DEFAULT 0,
  PRIMARY KEY (day, h)
) ENGINE=InnoDB;
