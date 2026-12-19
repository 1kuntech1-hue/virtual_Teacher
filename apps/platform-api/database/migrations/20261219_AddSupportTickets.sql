-- Apply this script to an existing Virtual Teacher database before deploying
-- the support-request endpoint. It is safe to run more than once.
CREATE TABLE IF NOT EXISTS SupportTickets (
    Id CHAR(36) NOT NULL,
    Name VARCHAR(120) NOT NULL,
    Email VARCHAR(256) NOT NULL,
    Subject VARCHAR(160) NOT NULL,
    Message VARCHAR(5000) NOT NULL,
    Status VARCHAR(20) NOT NULL DEFAULT 'Open',
    CreatedAtUtc DATETIME(6) NOT NULL,
    PRIMARY KEY (Id),
    INDEX IX_SupportTickets_Email_CreatedAtUtc (Email, CreatedAtUtc),
    INDEX IX_SupportTickets_Status_CreatedAtUtc (Status, CreatedAtUtc)
) CHARACTER SET utf8mb4;
