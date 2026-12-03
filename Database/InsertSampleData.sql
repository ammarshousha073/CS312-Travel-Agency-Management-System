/*
    CS312 - Travel Agency Management System
    Step 3: Insert sample data for testing and the demonstration.

    Run after CreateTables.sql (on empty tables):
        sqlcmd -S "(localdb)\MSSQLLocalDB" -E -b -i InsertSampleData.sql

    No user accounts are inserted. On first launch the application asks
    you to create the first Administrator, then you sign in with it.

    Booking totals, paid/remaining balances, booking status and trip
    seats are calculated from the inserted rows at the end of the script,
    so the sample data is always consistent.
*/
USE TravelAgencyDB;
GO
-- Required when writing to tables that have indexes on computed columns.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM dbo.Clients)
    OR EXISTS (SELECT 1 FROM dbo.Trips)
    OR EXISTS (SELECT 1 FROM dbo.Bookings)
    OR EXISTS (SELECT 1 FROM dbo.Payments)
    THROW 50002, 'Sample data requires empty agency records.', 1;

/* ---------------- Clients ---------------- */
INSERT INTO dbo.Clients (FullName, Phone, Email, Nationality, PassportOrId, Status, Address, Notes)
VALUES
 (N'Ahmed Hassan',      N'+20 100 123 4567', N'ahmed.hassan@example.com',   N'Egyptian',  N'A12345678', N'Active',   N'Nasr City, Cairo',      N'Prefers window seats'),
 (N'Mona Ibrahim',      N'+20 111 234 5678', N'mona.ibrahim@example.com',   N'Egyptian',  N'A23456789', N'Active',   N'Smouha, Alexandria',    NULL),
 (N'Omar Khaled',       N'+20 122 345 6789', N'omar.khaled@example.com',    N'Egyptian',  N'A34567890', N'Active',   N'Dokki, Giza',           N'Travels with family'),
 (N'Sara Mahmoud',      N'+20 106 456 7890', N'sara.mahmoud@example.com',   N'Egyptian',  N'A45678901', N'Active',   N'Heliopolis, Cairo',     NULL),
 (N'Youssef Adel',      N'+20 155 567 8901', N'youssef.adel@example.com',   N'Egyptian',  N'A56789012', N'Active',   N'Mansoura',              NULL),
 (N'Fatima Al-Sayed',   N'+966 50 123 4567', N'fatima.alsayed@example.com', N'Saudi',     N'K1234567',  N'Active',   N'Riyadh',                N'Vegetarian meals'),
 (N'Khalid Al-Mansour', N'+971 50 765 4321', N'khalid.mansour@example.com', N'Emirati',   N'U7654321',  N'Active',   N'Dubai',                 NULL),
 (N'Layla Nasser',      N'+962 79 555 1212', N'layla.nasser@example.com',   N'Jordanian', N'J9988776',  N'Active',   N'Amman',                 NULL),
 (N'Mostafa Samir',     N'+20 101 888 9999', N'mostafa.samir@example.com',  N'Egyptian',  N'A67890123', N'Active',   N'Tanta',                 NULL),
 (N'Nour El-Din Fathy', N'+20 128 777 6666', N'nour.fathy@example.com',     N'Egyptian',  N'A78901234', N'Inactive', N'Assiut',                N'Account closed by request');

/* ---------------- Trips ----------------
   AvailableSeats starts equal to Capacity and is recalculated below. */
INSERT INTO dbo.Trips (Destination, DepartureDate, Duration, Price, Capacity, AvailableSeats, Status, Description)
VALUES
 (N'Sharm El Sheikh', '2027-01-15', 5,  8500.00, 30, 30, N'Open',      N'Red Sea resort stay with snorkeling trip'),
 (N'Hurghada',        '2027-02-10', 4,  7200.00, 25, 25, N'Open',      N'All-inclusive beach holiday'),
 (N'Luxor & Aswan',   '2027-03-05', 6, 12500.00, 20, 20, N'Open',      N'Nile cruise with guided temple visits'),
 (N'Dubai',           '2027-01-28', 5, 28000.00, 15, 15, N'Open',      N'City tour, desert safari and Burj Khalifa'),
 (N'Istanbul',        '2027-04-12', 7, 32000.00, 20, 20, N'Open',      N'Historic peninsula and Bosphorus cruise'),
 (N'Paris',           '2027-05-20', 8, 55000.00, 12, 12, N'Open',      N'Paris highlights with Versailles day trip'),
 (N'Siwa Oasis',      '2026-11-20', 3,  6400.00, 18, 18, N'Open',      N'Desert camp and salt lakes (already departed)'),
 (N'Marsa Alam',      '2027-03-25', 4,  9800.00, 10, 10, N'Cancelled', N'Cancelled by the operator'),
 (N'Dahab',           '2027-02-20', 4,  5600.00,  4,  4, N'Open',      N'Small diving group - limited seats');

/* ---------------- Bookings ----------------
   TotalAmount = trip price x travelers. Paid starts at 0. */
INSERT INTO dbo.Bookings (ClientId, TripId, BookingDate, Travelers, TotalAmount, PaidAmount, RemainingAmount, Status, SpecialRequests)
SELECT v.ClientId, v.TripId, v.BookingDate, v.Travelers,
       t.Price * v.Travelers, 0, t.Price * v.Travelers, v.Status, v.SpecialRequests
FROM (VALUES
 ( 1, 1, CAST('2026-07-05' AS DATE), 2, N'Pending',   N'Sea view room'),
 ( 2, 4, CAST('2026-07-18' AS DATE), 2, N'Pending',   NULL),
 ( 3, 3, CAST('2026-08-02' AS DATE), 3, N'Pending',   N'One child seat'),
 ( 4, 7, CAST('2026-08-20' AS DATE), 4, N'Pending',   NULL),
 ( 5, 2, CAST('2026-09-10' AS DATE), 2, N'Pending',   NULL),
 ( 6, 5, CAST('2026-09-25' AS DATE), 1, N'Pending',   N'Vegetarian meals'),
 ( 1, 6, CAST('2026-10-03' AS DATE), 2, N'Pending',   N'Honeymoon package'),
 ( 7, 9, CAST('2026-10-15' AS DATE), 4, N'Pending',   N'Diving equipment rental'),
 ( 8, 1, CAST('2026-10-28' AS DATE), 3, N'Cancelled', N'Cancelled by client before payment'),
 ( 9, 2, CAST('2026-11-05' AS DATE), 1, N'Pending',   NULL),
 ( 2, 3, CAST('2026-11-19' AS DATE), 2, N'Pending',   NULL),
 ( 3, 4, CAST('2026-12-01' AS DATE), 1, N'Pending',   NULL)
) AS v (ClientId, TripId, BookingDate, Travelers, Status, SpecialRequests)
JOIN dbo.Trips AS t ON t.TripId = v.TripId
ORDER BY v.BookingDate;

/* ---------------- Payments ----------------
   Status = the booking's payment state after this receipt. */
INSERT INTO dbo.Payments (BookingId, Amount, PaymentMethod, PaymentDate, Status)
VALUES
 ( 1,  17000.00, N'Card',          '2026-07-05T10:30:00', N'Paid'),
 ( 2,  20000.00, N'Bank transfer', '2026-07-20T12:00:00', N'Partial'),
 ( 3,  15000.00, N'Cash',          '2026-08-02T14:15:00', N'Partial'),
 ( 4,  25600.00, N'Card',          '2026-08-21T09:45:00', N'Paid'),
 ( 2,  36000.00, N'Bank transfer', '2026-09-01T11:20:00', N'Paid'),
 ( 5,   7200.00, N'Cash',          '2026-09-10T16:00:00', N'Partial'),
 ( 6,  32000.00, N'Card',          '2026-09-26T13:10:00', N'Paid'),
 ( 7,  50000.00, N'Bank transfer', '2026-10-04T10:00:00', N'Partial'),
 ( 8,  22400.00, N'Cash',          '2026-10-15T15:30:00', N'Paid'),
 (11,  10000.00, N'Card',          '2026-11-20T12:45:00', N'Partial'),
 (11,  15000.00, N'Card',          '2026-12-01T10:05:00', N'Paid');

/* ---------------- Derived values ---------------- */
-- Booking balances from recorded payments; fully paid bookings become Confirmed.
UPDATE b
SET PaidAmount      = p.Paid,
    RemainingAmount = b.TotalAmount - p.Paid,
    Status          = CASE WHEN b.TotalAmount - p.Paid = 0 THEN N'Confirmed' ELSE N'Pending' END
FROM dbo.Bookings AS b
JOIN (SELECT BookingId, SUM(Amount) AS Paid FROM dbo.Payments GROUP BY BookingId) AS p
  ON p.BookingId = b.BookingId
WHERE b.Status <> N'Cancelled';

-- Seats: capacity minus travelers on non-cancelled bookings.
UPDATE t
SET AvailableSeats = t.Capacity - ISNULL(r.Reserved, 0),
    Status = CASE WHEN t.Status = N'Cancelled' THEN N'Cancelled'
                  WHEN t.Capacity - ISNULL(r.Reserved, 0) = 0 THEN N'Full'
                  ELSE N'Open' END
FROM dbo.Trips AS t
LEFT JOIN (SELECT TripId, SUM(Travelers) AS Reserved
           FROM dbo.Bookings WHERE Status <> N'Cancelled' GROUP BY TripId) AS r
  ON r.TripId = t.TripId;

COMMIT TRANSACTION;
PRINT 'Sample data inserted.';
GO
