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

-- licence keys made here (provider 'own'): one row per purchase or subscription. No email
-- address is stored, only a salted hash of it (to find the keys again for "I lost my key");
-- the key itself is stored encrypted with a secret that is not in the database.
CREATE TABLE IF NOT EXISTS lic_keys (
  id           BIGINT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY,
  key_hash     CHAR(64)       NOT NULL UNIQUE,   -- sha256 of the key
  key_enc      VARBINARY(255) NOT NULL,          -- the key, AES-256-GCM
  email_hash   CHAR(64)       NOT NULL,          -- sha256(lowercased address + secret salt)
  plan         VARCHAR(12)    NOT NULL,          -- monthly | annual | lifetime
  status       VARCHAR(10)    NOT NULL,          -- active | ended | refunded
  until        DATE           NULL,              -- end of the paid period (NULL: lifetime)
  provider     VARCHAR(16)    NOT NULL,          -- who took the payment (or 'manual')
  provider_ref VARCHAR(128)   NOT NULL,          -- their id for the purchase / subscription
  created      DATETIME       NOT NULL,
  updated      DATETIME       NOT NULL,
  mailed       DATETIME       NULL,              -- when the key email went out (NULL: not yet, sent on the next notice)
  UNIQUE KEY k_ref (provider, provider_ref),
  KEY k_email (email_hash)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
