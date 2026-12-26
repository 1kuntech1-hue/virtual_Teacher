CREATE TABLE IF NOT EXISTS TeacherRegistrationRequests (
    Id CHAR(36) NOT NULL PRIMARY KEY,
    UserId CHAR(36) NOT NULL,
    PhoneNumber VARCHAR(32) NOT NULL,
    Status VARCHAR(24) NOT NULL DEFAULT 'Pending',
    TenantId CHAR(36) NULL,
    VerifiedByName VARCHAR(120) NULL,
    RequestedAtUtc DATETIME(6) NOT NULL,
    ReviewedAtUtc DATETIME(6) NULL,
    INDEX IX_TeacherRegistrationRequests_UserId_Status (UserId, Status),
    INDEX IX_TeacherRegistrationRequests_Status_RequestedAtUtc (Status, RequestedAtUtc),
    CONSTRAINT FK_TeacherRegistrationRequests_AspNetUsers_UserId
        FOREIGN KEY (UserId) REFERENCES AspNetUsers (Id) ON DELETE CASCADE
) CHARACTER SET utf8mb4;
