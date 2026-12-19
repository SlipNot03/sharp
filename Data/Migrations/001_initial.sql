CREATE TABLE Units (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL CHECK (length(trim(Name)) > 0),
    Kind INTEGER NOT NULL CHECK (Kind BETWEEN 0 AND 3),
    ParentId INTEGER REFERENCES Units(Id) DEFERRABLE INITIALLY DEFERRED,
    CHECK (ParentId IS NULL OR ParentId <> Id)
);
CREATE UNIQUE INDEX IX_Units_Organization ON Units(Kind) WHERE Kind = 0;
CREATE UNIQUE INDEX IX_Units_HumanResources ON Units(Kind) WHERE Kind = 3;
CREATE INDEX IX_Units_Parent ON Units(ParentId);

CREATE TABLE Employees (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    FullName TEXT NOT NULL CHECK (length(trim(FullName)) > 0),
    BirthDate TEXT NOT NULL,
    Phone TEXT NOT NULL,
    Email TEXT NOT NULL
);
CREATE INDEX IX_Employees_Name ON Employees(FullName);

CREATE TABLE Positions (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    UnitId INTEGER NOT NULL REFERENCES Units(Id) DEFERRABLE INITIALLY DEFERRED,
    Title TEXT NOT NULL CHECK (length(trim(Title)) > 0),
    IsManager INTEGER NOT NULL CHECK (IsManager IN (0, 1)),
    Capacity TEXT NOT NULL CHECK (CAST(Capacity AS REAL) > 0),
    Salary TEXT NOT NULL CHECK (CAST(Salary AS REAL) > 0)
);
CREATE INDEX IX_Positions_Unit ON Positions(UnitId);
CREATE UNIQUE INDEX IX_Positions_Manager ON Positions(UnitId) WHERE IsManager = 1;

CREATE TABLE Assignments (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    EmployeeId INTEGER NOT NULL REFERENCES Employees(Id) ON DELETE CASCADE,
    PositionId INTEGER NOT NULL REFERENCES Positions(Id) DEFERRABLE INITIALLY DEFERRED,
    Fraction TEXT NOT NULL CHECK (CAST(Fraction AS REAL) > 0),
    StartDate TEXT NOT NULL,
    EndDate TEXT,
    CHECK (EndDate IS NULL OR EndDate >= StartDate)
);
CREATE INDEX IX_Assignments_Employee ON Assignments(EmployeeId);
CREATE INDEX IX_Assignments_ActivePosition ON Assignments(PositionId) WHERE EndDate IS NULL;
