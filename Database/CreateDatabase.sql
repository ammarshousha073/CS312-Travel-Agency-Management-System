/*
    CS312 - Travel Agency Management System
    Step 1: Create the SQL Server database.

    Run against SQL Server LocalDB, for example:
        sqlcmd -S "(localdb)\MSSQLLocalDB" -E -b -i CreateDatabase.sql
*/
USE master;
GO

IF DB_ID(N'TravelAgencyDB') IS NULL
    CREATE DATABASE TravelAgencyDB;
ELSE
    PRINT 'Database TravelAgencyDB already exists.';
GO

-- Confirm in a separate batch so a failed CREATE is never reported as success.
IF DB_ID(N'TravelAgencyDB') IS NULL
    THROW 50000, 'TravelAgencyDB was not created. Check the errors above (for example, a TravelAgencyDB.mdf file left by another instance).', 1;
PRINT 'Database TravelAgencyDB is ready.';
GO
