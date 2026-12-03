/*
    CS312 - Travel Agency Management System
    Step 2: Create tables, primary keys, foreign keys, constraints and indexes.

    Run only on a fresh database. This script refuses to overwrite existing tables.
    Run it after CreateDatabase.sql:
        sqlcmd -S "(localdb)\MSSQLLocalDB" -E -b -i CreateTables.sql

    Relationships:
        Clients 1 ---- * Bookings * ---- 1 Trips
        Bookings 1 ---- * Payments
        Users is independent (application accounts and roles).
*/
USE TravelAgencyDB;
GO
-- Required for the UNIQUE indexes on the computed BookingNumber / PaymentNumber columns.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Keep setup atomic and reject an existing schema before any DDL.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF EXISTS (
    SELECT 1 FROM sys.tables
    WHERE schema_id = SCHEMA_ID(N'dbo')
      AND name IN (N'Users', N'Clients', N'Trips', N'Bookings', N'Payments')
)
    THROW 50001, 'Agency tables already exist. Use a fresh database for setup.', 1;
/* ---------------------------------------------------------------
   Users: application accounts. Passwords are stored as a salted
   PBKDF2-SHA256 hash in the form "<salt base64>.<hash base64>".
---------------------------------------------------------------- */
CREATE TABLE dbo.Users
(
    UserId        INT IDENTITY(1,1) NOT NULL,
    FullName      NVARCHAR(100)     NOT NULL,
    Username      NVARCHAR(32)      NOT NULL,
    Email         NVARCHAR(254)     NOT NULL,
    PasswordHash  NVARCHAR(200)     NOT NULL,
    Role          NVARCHAR(20)      NOT NULL CONSTRAINT DF_Users_Role   DEFAULT (N'Agent'),
    Status        NVARCHAR(10)      NOT NULL CONSTRAINT DF_Users_Status DEFAULT (N'Active'),
    CreatedAt     DATETIME2(3)      NOT NULL CONSTRAINT DF_Users_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt     DATETIME2(3)      NOT NULL CONSTRAINT DF_Users_UpdatedAt DEFAULT (SYSUTCDATETIME()),

    CONSTRAINT PK_Users PRIMARY KEY (UserId),
    CONSTRAINT UQ_Users_Username UNIQUE (Username),
    CONSTRAINT UQ_Users_Email    UNIQUE (Email),
    CONSTRAINT CK_Users_FullName CHECK (LEN(LTRIM(RTRIM(FullName))) > 0),
    CONSTRAINT CK_Users_Username CHECK (LEN(Username) >= 3),
    CONSTRAINT CK_Users_Role     CHECK (Role IN (N'Administrator', N'Agent', N'Accountant', N'Viewer')),
    CONSTRAINT CK_Users_Status   CHECK (Status IN (N'Active', N'Inactive'))
);

/* ---------------------------------------------------------------
   Clients: travelers who make bookings.
---------------------------------------------------------------- */
CREATE TABLE dbo.Clients
(
    ClientId      INT IDENTITY(1,1) NOT NULL,
    FullName      NVARCHAR(100)     NOT NULL,
    Phone         NVARCHAR(25)      NOT NULL,
    Email         NVARCHAR(254)     NOT NULL,
    Nationality   NVARCHAR(50)      NOT NULL,
    PassportOrId  NVARCHAR(50)      NULL,
    Status        NVARCHAR(10)      NOT NULL CONSTRAINT DF_Clients_Status DEFAULT (N'Active'),
    Address       NVARCHAR(200)     NULL,
    Notes         NVARCHAR(500)     NULL,
    CreatedAt     DATETIME2(3)      NOT NULL CONSTRAINT DF_Clients_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt     DATETIME2(3)      NOT NULL CONSTRAINT DF_Clients_UpdatedAt DEFAULT (SYSUTCDATETIME()),

    CONSTRAINT PK_Clients PRIMARY KEY (ClientId),
    CONSTRAINT UQ_Clients_Email UNIQUE (Email),
    CONSTRAINT CK_Clients_FullName CHECK (LEN(LTRIM(RTRIM(FullName))) > 0),
    CONSTRAINT CK_Clients_Status   CHECK (Status IN (N'Active', N'Inactive'))
);

/* ---------------------------------------------------------------
   Trips: travel packages with limited seats.
   AvailableSeats is reduced when a booking is created and restored
   when a booking is cancelled (done inside one ADO.NET transaction).
---------------------------------------------------------------- */
CREATE TABLE dbo.Trips
(
    TripId          INT IDENTITY(1,1) NOT NULL,
    Destination     NVARCHAR(100)     NOT NULL,
    DepartureDate   DATE              NOT NULL,
    Duration        INT               NOT NULL,
    Price           DECIMAL(12,2)     NOT NULL,
    Capacity        INT               NOT NULL,
    AvailableSeats  INT               NOT NULL,
    Status          NVARCHAR(10)      NOT NULL CONSTRAINT DF_Trips_Status DEFAULT (N'Open'),
    Description     NVARCHAR(500)     NULL,
    CreatedAt       DATETIME2(3)      NOT NULL CONSTRAINT DF_Trips_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt       DATETIME2(3)      NOT NULL CONSTRAINT DF_Trips_UpdatedAt DEFAULT (SYSUTCDATETIME()),

    CONSTRAINT PK_Trips PRIMARY KEY (TripId),
    CONSTRAINT CK_Trips_Destination CHECK (LEN(LTRIM(RTRIM(Destination))) > 0),
    CONSTRAINT CK_Trips_Duration    CHECK (Duration > 0),
    CONSTRAINT CK_Trips_Price       CHECK (Price >= 0),
    CONSTRAINT CK_Trips_Capacity    CHECK (Capacity > 0),
    CONSTRAINT CK_Trips_Seats       CHECK (AvailableSeats BETWEEN 0 AND Capacity),
    CONSTRAINT CK_Trips_Status      CHECK (Status IN (N'Open', N'Full', N'Cancelled'))
);

CREATE INDEX IX_Trips_Destination ON dbo.Trips (Destination);

/* ---------------------------------------------------------------
   Bookings: a client reserves seats on a trip.
   BookingNumber is generated from the identity value (BK-000001).
   Paid + Remaining must always equal Total.
---------------------------------------------------------------- */
CREATE TABLE dbo.Bookings
(
    BookingId        INT IDENTITY(1,1) NOT NULL,
    BookingNumber    AS (CAST(N'BK-' + RIGHT(N'000000' + CAST(BookingId AS NVARCHAR(10)), 6) AS NVARCHAR(20))) PERSISTED,
    ClientId         INT               NOT NULL,
    TripId           INT               NOT NULL,
    BookingDate      DATE              NOT NULL,
    Travelers        INT               NOT NULL,
    TotalAmount      DECIMAL(12,2)     NOT NULL,
    PaidAmount       DECIMAL(12,2)     NOT NULL CONSTRAINT DF_Bookings_Paid DEFAULT (0),
    RemainingAmount  DECIMAL(12,2)     NOT NULL,
    Status           NVARCHAR(10)      NOT NULL CONSTRAINT DF_Bookings_Status DEFAULT (N'Pending'),
    SpecialRequests  NVARCHAR(500)     NULL,
    CreatedAt        DATETIME2(3)      NOT NULL CONSTRAINT DF_Bookings_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt        DATETIME2(3)      NOT NULL CONSTRAINT DF_Bookings_UpdatedAt DEFAULT (SYSUTCDATETIME()),

    CONSTRAINT PK_Bookings PRIMARY KEY (BookingId),
    CONSTRAINT UQ_Bookings_BookingNumber UNIQUE (BookingNumber),
    CONSTRAINT FK_Bookings_Clients FOREIGN KEY (ClientId) REFERENCES dbo.Clients (ClientId),
    CONSTRAINT FK_Bookings_Trips   FOREIGN KEY (TripId)   REFERENCES dbo.Trips (TripId),
    CONSTRAINT CK_Bookings_Travelers CHECK (Travelers > 0),
    CONSTRAINT CK_Bookings_Amounts   CHECK (TotalAmount >= 0 AND PaidAmount >= 0 AND RemainingAmount >= 0
                                            AND PaidAmount + RemainingAmount = TotalAmount),
    CONSTRAINT CK_Bookings_Status    CHECK (Status IN (N'Pending', N'Confirmed', N'Cancelled'))
);

CREATE INDEX IX_Bookings_ClientId ON dbo.Bookings (ClientId);
CREATE INDEX IX_Bookings_TripId   ON dbo.Bookings (TripId);

/* ---------------------------------------------------------------
   Payments: receipts recorded against a booking.
   Status is the booking's payment state after this receipt
   (Partial while a balance remains, Paid when fully settled).
---------------------------------------------------------------- */
CREATE TABLE dbo.Payments
(
    PaymentId         INT IDENTITY(1,1) NOT NULL,
    PaymentNumber     AS (CAST(N'PM-' + RIGHT(N'000000' + CAST(PaymentId AS NVARCHAR(10)), 6) AS NVARCHAR(20))) PERSISTED,
    ReceiptReference  AS (CAST(N'RC-' + RIGHT(N'000000' + CAST(PaymentId AS NVARCHAR(10)), 6) AS NVARCHAR(20))) PERSISTED,
    BookingId         INT               NOT NULL,
    Amount            DECIMAL(12,2)     NOT NULL,
    PaymentMethod     NVARCHAR(20)      NOT NULL,
    PaymentDate       DATETIME2(3)      NOT NULL CONSTRAINT DF_Payments_PaymentDate DEFAULT (SYSUTCDATETIME()),
    Status            NVARCHAR(10)      NOT NULL,
    CreatedAt         DATETIME2(3)      NOT NULL CONSTRAINT DF_Payments_CreatedAt DEFAULT (SYSUTCDATETIME()),

    CONSTRAINT PK_Payments PRIMARY KEY (PaymentId),
    CONSTRAINT UQ_Payments_PaymentNumber    UNIQUE (PaymentNumber),
    CONSTRAINT UQ_Payments_ReceiptReference UNIQUE (ReceiptReference),
    CONSTRAINT FK_Payments_Bookings FOREIGN KEY (BookingId) REFERENCES dbo.Bookings (BookingId),
    CONSTRAINT CK_Payments_Amount   CHECK (Amount > 0),
    CONSTRAINT CK_Payments_Method   CHECK (PaymentMethod IN (N'Cash', N'Card', N'Bank transfer')),
    CONSTRAINT CK_Payments_Status   CHECK (Status IN (N'Partial', N'Paid'))
);

CREATE INDEX IX_Payments_BookingId   ON dbo.Payments (BookingId);
CREATE INDEX IX_Payments_PaymentDate ON dbo.Payments (PaymentDate);

COMMIT TRANSACTION;
PRINT 'Tables Users, Clients, Trips, Bookings and Payments created.';
