using Personnel.Models;
using Personnel.Repositories;

namespace Personnel.Services;

public class PersonnelService(OrganizationRepository repository) {
    public string DatabasePath => repository.DatabasePath;
    public OrganizationData GetData() => repository.GetData();

    private T Change<T>(Func<OrganizationData, T> action) => repository.Change(data => {
        var result = action(data);
        OrganizationValidator.Validate(data);
        return result;
    });

    public int SaveUnit(Unit unit) => Change(data => {
        var value = unit with { Name = unit.Name.Trim() };
        if (value.Id == 0) value = value with { Id = data.NextUnitId };
        Save(data.Units, value, unit.Id == 0);
        return value.Id;
    });

    public int SaveEmployee(Employee employee) => Change(data => {
        var value = employee with { FullName = employee.FullName.Trim(), Phone = employee.Phone.Trim(), Email = employee.Email.Trim() };
        if (value.Id == 0) value = value with { Id = data.NextEmployeeId };
        Save(data.Employees, value, employee.Id == 0);
        return value.Id;
    });

    public int SavePosition(StaffPosition position) => Change(data => {
        var value = position with { Title = position.Title.Trim() };
        if (value.Id == 0) value = value with { Id = data.NextPositionId };
        else {
            var old = Find(data.Positions, value.Id);
            if (old.UnitId != value.UnitId && data.Assignments.Any(a => a.PositionId == value.Id))
                throw new ArgumentException("Позицию с историей нельзя переносить в другой отдел. Создайте новую позицию и переведите сотрудника.");
        }
        Save(data.Positions, value, position.Id == 0);
        return value.Id;
    });

    public void DeleteUnit(int id) => Change(data => {
        Find(data.Units, id);
        if (data.Units.Any(u => u.ParentId == id) || data.Positions.Any(p => p.UnitId == id))
            throw new ArgumentException("Сначала удалите дочерние подразделения и штатные позиции.");
        return data.Units.RemoveAll(u => u.Id == id);
    });

    public void DeletePosition(int id) => Change(data => {
        Find(data.Positions, id);
        if (data.Assignments.Any(a => a.PositionId == id))
            throw new ArgumentException("Нельзя удалить штатную позицию с назначениями, включая историю.");
        return data.Positions.RemoveAll(p => p.Id == id);
    });

    public void DeleteEmployee(int id) => Change(data => {
        Find(data.Employees, id);
        data.Assignments.RemoveAll(a => a.EmployeeId == id);
        return data.Employees.RemoveAll(e => e.Id == id);
    });

    public int Assign(int employeeId, int positionId, decimal fraction) => Change(data => {
        var assignment = new Assignment {
            Id = data.NextAssignmentId, EmployeeId = employeeId, PositionId = positionId,
            Fraction = fraction, StartDate = DateTime.Today
        };
        data.Assignments.Add(assignment);
        return assignment.Id;
    });

    public int Transfer(int assignmentId, int targetPositionId, decimal fraction) => Change(data => {
        var old = Find(data.Assignments, assignmentId);
        if (old.EndDate != null) throw new ArgumentException("Назначение уже завершено.");
        Save(data.Assignments, old with { EndDate = DateTime.Today }, false);
        var next = new Assignment {
            Id = data.NextAssignmentId, EmployeeId = old.EmployeeId, PositionId = targetPositionId,
            Fraction = fraction, StartDate = DateTime.Today
        };
        data.Assignments.Add(next);
        return next.Id;
    });

    public void EndAssignment(int id) => Change(data => {
        var old = Find(data.Assignments, id);
        if (old.EndDate != null) throw new ArgumentException("Назначение уже завершено.");
        Save(data.Assignments, old with { EndDate = DateTime.Today }, false);
        return 0;
    });

    public void Dismiss(int employeeId) => Change(data => {
        Find(data.Employees, employeeId);
        var active = data.Assignments.Where(a => a.EmployeeId == employeeId && a.EndDate == null).ToList();
        if (active.Count == 0) throw new ArgumentException("У сотрудника нет действующих назначений.");
        foreach (var a in active) Save(data.Assignments, a with { EndDate = DateTime.Today }, false);
        return 0;
    });

    public void ReplaceData(OrganizationData data) {
        OrganizationValidator.Validate(data);
        repository.Replace(data);
    }

    public List<EmployeeRow> FindEmployees(EmployeeFilter filter) {
        var data = GetData();
        var units = data.Units.ToDictionary(u => u.Id);
        var positions = data.Positions.ToDictionary(p => p.Id);
        var assignments = data.Assignments.ToLookup(a => a.EmployeeId);
        var rows = new List<EmployeeRow>();
        foreach (var employee in data.Employees) {
            var history = assignments[employee.Id].ToList();
            var active = history.Where(a => a.EndDate == null).ToList();
            var status = active.Count > 0 ? EmploymentStatus.Working : history.Count > 0 ? EmploymentStatus.Dismissed : EmploymentStatus.NotHired;
            if (!employee.FullName.Contains(filter.Name, StringComparison.OrdinalIgnoreCase) || (filter.Status != EmploymentStatus.All && status != filter.Status)) continue;
            // Для уволенных фильтры относятся к последним завершённым назначениям.
            var relevant = active.Count > 0 ? active : history.Where(a => a.EndDate == history.Max(h => h.EndDate)).ToList();
            bool Match(Assignment a) {
                var p = positions[a.PositionId];
                var u = units[p.UnitId];
                int? direction = u.Kind == UnitKind.Direction ? u.Id : u.Kind == UnitKind.Department ? u.ParentId : null;
                return (filter.UnitId == null || p.UnitId == filter.UnitId)
                    && (filter.DirectionId == null || direction == filter.DirectionId)
                    && p.Title.Contains(filter.Position, StringComparison.OrdinalIgnoreCase);
            }
            bool hasAssignmentFilter = filter.UnitId != null || filter.DirectionId != null || filter.Position.Length > 0;
            if (hasAssignmentFilter && !relevant.Any(Match)) continue;
            rows.Add(new EmployeeRow(employee.Id, employee.FullName,
                string.Join(", ", relevant.Select(a => units[positions[a.PositionId].UnitId].Name).Distinct().Order()),
                string.Join(", ", relevant.Select(a => positions[a.PositionId].Title).Distinct().Order()),
                decimal.Round(active.Sum(a => a.Fraction * positions[a.PositionId].Salary), 2, MidpointRounding.AwayFromZero), status));
        }
        IOrderedEnumerable<EmployeeRow> ordered = filter.Sort switch {
            EmployeeSort.Department => filter.Descending ? rows.OrderByDescending(r => r.Departments, StringComparer.CurrentCultureIgnoreCase) : rows.OrderBy(r => r.Departments, StringComparer.CurrentCultureIgnoreCase),
            EmployeeSort.Salary => filter.Descending ? rows.OrderByDescending(r => r.Salary) : rows.OrderBy(r => r.Salary),
            _ => filter.Descending ? rows.OrderByDescending(r => r.FullName, StringComparer.CurrentCultureIgnoreCase) : rows.OrderBy(r => r.FullName, StringComparer.CurrentCultureIgnoreCase)
        };
        return ordered.ThenBy(r => r.Id).ToList();
    }

    private static T Find<T>(List<T> items, int id) where T : IEntity =>
        items.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException($"Объект с ID {id} не найден.");
    private static void Save<T>(List<T> items, T value, bool isNew) where T : IEntity {
        if (isNew) items.Add(value);
        else {
            var index = items.FindIndex(x => x.Id == value.Id);
            if (index < 0) throw new ArgumentException($"Объект с ID {value.Id} не найден.");
            items[index] = value;
        }
    }
}
