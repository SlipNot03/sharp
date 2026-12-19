using System.Globalization;
using Microsoft.Data.Sqlite;
using Personnel.Data;
using Personnel.Models;

namespace Personnel.Repositories;

public class OrganizationRepository(DatabaseContext context) {
    public string DatabasePath => context.DatabasePath;
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public OrganizationData GetData() {
        using var connection = context.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        var data = Read(connection, transaction);
        transaction.Commit();
        return data;
    }

    public T Change<T>(Func<OrganizationData, T> change) {
        using var connection = context.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var before = Read(connection, transaction);
        // Записи — records: сервис заменяет их копиями, не изменяя исходные объекты.
        var after = Copy(before);
        var result = change(after);
        Persist(connection, transaction, before, after);
        transaction.Commit();
        return result;
    }

    public void Replace(OrganizationData data) {
        using var connection = context.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        Execute(connection, transaction, "DELETE FROM Assignments WHERE Id > 0;");
        Execute(connection, transaction, "DELETE FROM Positions WHERE Id > 0;");
        Execute(connection, transaction, "DELETE FROM Employees WHERE Id > 0;");
        Execute(connection, transaction, "DELETE FROM Units WHERE Id > 0;");
        Persist(connection, transaction, new OrganizationData(), data);
        transaction.Commit();
    }

    private static OrganizationData Copy(OrganizationData d) => new() {
        Units = [.. d.Units], Employees = [.. d.Employees], Positions = [.. d.Positions], Assignments = [.. d.Assignments],
        NextUnitId = d.NextUnitId, NextEmployeeId = d.NextEmployeeId,
        NextPositionId = d.NextPositionId, NextAssignmentId = d.NextAssignmentId
    };

    private static OrganizationData Read(SqliteConnection c, SqliteTransaction t) {
        var data = new OrganizationData();
        ReadRows(c, t, "SELECT Id, Name, Kind, ParentId FROM Units ORDER BY Id", r => data.Units.Add(new Unit {
            Id = r.GetInt32(0), Name = r.GetString(1), Kind = (UnitKind)r.GetInt32(2), ParentId = r.IsDBNull(3) ? null : r.GetInt32(3)
        }));
        ReadRows(c, t, "SELECT Id, FullName, BirthDate, Phone, Email FROM Employees ORDER BY Id", r => data.Employees.Add(new Employee {
            Id = r.GetInt32(0), FullName = r.GetString(1), BirthDate = Date(r.GetString(2)), Phone = r.GetString(3), Email = r.GetString(4)
        }));
        ReadRows(c, t, "SELECT Id, UnitId, Title, IsManager, Capacity, Salary FROM Positions ORDER BY Id", r => data.Positions.Add(new StaffPosition {
            Id = r.GetInt32(0), UnitId = r.GetInt32(1), Title = r.GetString(2), IsManager = r.GetBoolean(3),
            Capacity = decimal.Parse(r.GetString(4), Culture), Salary = decimal.Parse(r.GetString(5), Culture)
        }));
        ReadRows(c, t, "SELECT Id, EmployeeId, PositionId, Fraction, StartDate, EndDate FROM Assignments ORDER BY Id", r => data.Assignments.Add(new Assignment {
            Id = r.GetInt32(0), EmployeeId = r.GetInt32(1), PositionId = r.GetInt32(2), Fraction = decimal.Parse(r.GetString(3), Culture),
            StartDate = Date(r.GetString(4)), EndDate = r.IsDBNull(5) ? null : Date(r.GetString(5))
        }));
        var next = new Dictionary<string, int>();
        ReadRows(c, t, "SELECT name, seq FROM sqlite_sequence", r => next[r.GetString(0)] = checked(r.GetInt32(1) + 1));
        data.NextUnitId = next.GetValueOrDefault("Units", 1);
        data.NextEmployeeId = next.GetValueOrDefault("Employees", 1);
        data.NextPositionId = next.GetValueOrDefault("Positions", 1);
        data.NextAssignmentId = next.GetValueOrDefault("Assignments", 1);
        return data;
    }

    private static DateTime Date(string text) => DateTime.ParseExact(text, "yyyy-MM-dd", Culture);
    private static void ReadRows(SqliteConnection c, SqliteTransaction t, string sql, Action<SqliteDataReader> read) {
        using var command = c.CreateCommand();
        command.Transaction = t;
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read()) read(reader);
    }

    private static void Persist(SqliteConnection c, SqliteTransaction t, OrganizationData old, OrganizationData data) {
        DeleteMissing(c, t, "Assignments", old.Assignments, data.Assignments);
        DeleteMissing(c, t, "Positions", old.Positions, data.Positions);
        DeleteMissing(c, t, "Employees", old.Employees, data.Employees);
        DeleteMissing(c, t, "Units", old.Units, data.Units);
        foreach (var u in Changed(old.Units, data.Units)) Execute(c, t,
            "INSERT INTO Units (Id, Name, Kind, ParentId) VALUES (@p0,@p1,@p2,@p3) ON CONFLICT(Id) DO UPDATE SET Name=@p1, Kind=@p2, ParentId=@p3;",
            u.Id, u.Name, (int)u.Kind, u.ParentId);
        foreach (var e in Changed(old.Employees, data.Employees)) Execute(c, t,
            "INSERT INTO Employees (Id, FullName, BirthDate, Phone, Email) VALUES (@p0,@p1,@p2,@p3,@p4) ON CONFLICT(Id) DO UPDATE SET FullName=@p1, BirthDate=@p2, Phone=@p3, Email=@p4;",
            e.Id, e.FullName, e.BirthDate, e.Phone, e.Email);
        foreach (var p in Changed(old.Positions, data.Positions)) Execute(c, t,
            "INSERT INTO Positions (Id, UnitId, Title, IsManager, Capacity, Salary) VALUES (@p0,@p1,@p2,@p3,@p4,@p5) ON CONFLICT(Id) DO UPDATE SET UnitId=@p1, Title=@p2, IsManager=@p3, Capacity=@p4, Salary=@p5;",
            p.Id, p.UnitId, p.Title, p.IsManager, p.Capacity, p.Salary);
        foreach (var a in Changed(old.Assignments, data.Assignments)) Execute(c, t,
            "INSERT INTO Assignments (Id, EmployeeId, PositionId, Fraction, StartDate, EndDate) VALUES (@p0,@p1,@p2,@p3,@p4,@p5) ON CONFLICT(Id) DO UPDATE SET EmployeeId=@p1, PositionId=@p2, Fraction=@p3, StartDate=@p4, EndDate=@p5;",
            a.Id, a.EmployeeId, a.PositionId, a.Fraction, a.StartDate, a.EndDate);
    }

    private static IEnumerable<T> Changed<T>(List<T> before, List<T> after) where T : IEntity {
        var old = before.ToDictionary(x => x.Id);
        return after.Where(x => !old.TryGetValue(x.Id, out var previous) || !EqualityComparer<T>.Default.Equals(x, previous));
    }
    private static void DeleteMissing<T>(SqliteConnection c, SqliteTransaction t, string table, List<T> before, List<T> after) where T : IEntity {
        var ids = after.Select(x => x.Id).ToHashSet();
        foreach (var item in before.Where(x => !ids.Contains(x.Id)))
            Execute(c, t, $"DELETE FROM {table} WHERE Id=@p0", item.Id);
    }
    private static void Execute(SqliteConnection c, SqliteTransaction t, string sql, params object?[] values) {
        using var command = c.CreateCommand();
        command.Transaction = t;
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++) {
            object value = values[i] switch {
                null => DBNull.Value,
                decimal number => number.ToString(Culture),
                DateTime date => date.ToString("yyyy-MM-dd", Culture),
                var other => other
            };
            command.Parameters.AddWithValue($"@p{i}", value);
        }
        command.ExecuteNonQuery();
    }
}
