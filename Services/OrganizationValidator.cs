using System.Net.Mail;
using Personnel.Models;

namespace Personnel.Services;

public static class OrganizationValidator {
    public static void Validate(OrganizationData data) {
        if (data == null || data.Version != 1) Fail("Неподдерживаемая версия XML.");
        CheckIds(data!.Units, "подразделений");
        CheckIds(data.Employees, "сотрудников");
        CheckIds(data.Positions, "штатных позиций");
        CheckIds(data.Assignments, "назначений");
        var units = data.Units.ToDictionary(u => u.Id);
        var people = data.Employees.ToDictionary(e => e.Id);
        var positions = data.Positions.ToDictionary(p => p.Id);
        if (units.Count > 0 && units.Values.Count(u => u.Kind == UnitKind.Organization) != 1)
            Fail("Должна быть ровно одна организация.");
        if (units.Values.Count(u => u.Kind == UnitKind.HumanResources) > 1)
            Fail("В организации может быть только один отдел кадров.");
        foreach (var unit in units.Values) {
            Required(unit.Name, "Название подразделения");
            if (!Enum.IsDefined(unit.Kind)) Fail("Неизвестный тип подразделения.");
            if (unit.Kind == UnitKind.Organization) {
                if (unit.ParentId != null) Fail("Организация не может иметь родителя.");
            } else {
                if (unit.ParentId == null || !units.TryGetValue(unit.ParentId.Value, out var parent))
                    Fail("Родительское подразделение не найдено.");
                var expected = unit.Kind == UnitKind.Department ? UnitKind.Direction : UnitKind.Organization;
                if (units[unit.ParentId!.Value].Kind != expected)
                    Fail("Направления и отдел кадров подчиняются организации; отделы — направлениям.");
            }
        }
        foreach (var employee in people.Values) {
            Required(employee.FullName, "ФИО");
            if (employee.BirthDate <= DateTime.MinValue || employee.BirthDate > DateTime.Today || employee.BirthDate.TimeOfDay != TimeSpan.Zero)
                Fail("Укажите корректную дату рождения не позднее сегодняшней.");
            if (employee.Email == null || employee.Phone == null) Fail("Контакты не могут быть null.");
            if (employee.Email!.Length > 0 && (!MailAddress.TryCreate(employee.Email, out var address) || address.Address != employee.Email))
                Fail("Некорректный e-mail.");
        }
        foreach (var position in positions.Values) {
            Required(position.Title, "Название должности");
            if (!units.TryGetValue(position.UnitId, out var unit)) Fail("Подразделение штатной позиции не найдено.");
            if (position.Capacity <= 0 || position.Salary <= 0) Fail("Количество ставок и оклад должны быть положительными.");
            if (position.IsManager && position.Capacity != 1) Fail("Для руководящей позиции предусмотрена одна ставка.");
            if (unit!.Kind is UnitKind.Organization or UnitKind.Direction && !position.IsManager)
                Fail("На уровне организации и направления допускаются только руководящие позиции.");
            if (data.Positions.Count(p => p.UnitId == position.UnitId && p.IsManager) > 1)
                Fail("У подразделения может быть только одна руководящая позиция.");
        }
        foreach (var assignment in data.Assignments) {
            if (!people.TryGetValue(assignment.EmployeeId, out var employee) || !positions.ContainsKey(assignment.PositionId))
                Fail("Сотрудник или штатная позиция назначения не найдены.");
            if (assignment.Fraction <= 0) Fail("Доля ставки должна быть положительной.");
            if (assignment.StartDate < employee!.BirthDate || assignment.StartDate > DateTime.Today || assignment.StartDate.TimeOfDay != TimeSpan.Zero)
                Fail("Некорректная дата начала назначения.");
            if (assignment.EndDate is DateTime end && (end < assignment.StartDate || end > DateTime.Today || end.TimeOfDay != TimeSpan.Zero))
                Fail("Некорректная дата завершения назначения.");
        }
        try {
            foreach (var group in data.Assignments.Where(a => a.EndDate == null).GroupBy(a => a.PositionId)) {
                var position = positions[group.Key];
                if (group.Sum(a => a.Fraction) > position.Capacity)
                    Fail($"Недостаточно ставок: {position.Title}. Лимит: {position.Capacity}.");
                if (position.IsManager && group.Select(a => a.EmployeeId).Distinct().Count() > 1)
                    Fail("У подразделения не может быть двух действующих руководителей.");
            }
            foreach (var group in data.Assignments.Where(a => a.EndDate == null).GroupBy(a => a.EmployeeId))
                _ = group.Sum(a => a.Fraction * positions[a.PositionId].Salary);
        } catch (OverflowException) {
            Fail("Значения ставок или окладов слишком велики для расчёта.");
        }
    }

    private static void CheckIds<T>(List<T>? items, string name) where T : class, IEntity {
        if (items == null || items.Any(x => x == null || x.Id <= 0) || items.Select(x => x.Id).Distinct().Count() != items.Count)
            Fail($"Некорректные или повторяющиеся ID в списке {name}.");
    }
    private static void Required(string? text, string name) {
        if (string.IsNullOrWhiteSpace(text)) Fail($"{name} не может быть пустым.");
    }
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Fail(string message) => throw new ArgumentException(message);
}
