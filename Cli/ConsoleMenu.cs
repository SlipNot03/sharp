using System.Globalization;
using Microsoft.Data.Sqlite;
using Personnel.Models;
using Personnel.Services;

namespace Personnel.Cli;

public class ConsoleMenu(PersonnelService service, XmlService xml) {
    public void Run() {
        Console.WriteLine("УЧЁТ СОТРУДНИКОВ ОРГАНИЗАЦИИ");
        Console.WriteLine("В любом поле введите «отмена», чтобы вернуться в главное меню.");
        while (true) {
            try {
                Console.WriteLine("\n1. Структура организации\n2. Подразделения\n3. Штатное расписание\n4. Сотрудники\n5. Кадровые операции и история\n6. Фильтрация и сортировка\n7. Импорт XML (полная замена)\n8. Экспорт XML\n0. Выход");
                switch (Read("Действие")) {
                    case "1": ShowStructure(); break;
                    case "2": UnitsMenu(); break;
                    case "3": PositionsMenu(); break;
                    case "4": EmployeesMenu(); break;
                    case "5": HrMenu(); break;
                    case "6": Search(); break;
                    case "7": Import(); break;
                    case "8": Export(); break;
                    case "0": Console.WriteLine("Работа завершена."); return;
                    default: Console.WriteLine("Неизвестная команда."); break;
                }
            } catch (EndOfStreamException) {
                Console.WriteLine("\nВвод завершён.");
                return;
            } catch (OperationCanceledException) {
                Console.WriteLine("Действие отменено.");
            } catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or SqliteException or OverflowException or InvalidDataException) {
                Console.WriteLine($"Ошибка: {error.Message}");
            }
        }
    }

    private void UnitsMenu() {
        ShowUnits();
        Console.WriteLine("1. Добавить\n2. Изменить\n3. Удалить\n0. Назад");
        switch (Read("Действие")) {
            case "1": EditUnit(null); break;
            case "2": EditUnit(Find(service.GetData().Units, ReadId("ID подразделения"))); break;
            case "3": {
                int id = ReadId("ID подразделения");
                if (Confirm("Удалить подразделение?")) { service.DeleteUnit(id); Done(); }
                break;
            }
            case "0": break;
            default: Console.WriteLine("Неизвестная команда."); break;
        }
    }

    private void EditUnit(Unit? old) {
        var name = Required("Название", old?.Name);
        Console.WriteLine("Тип: 0 — организация, 1 — направление, 2 — отдел, 3 — отдел кадров");
        var kind = ReadEnum<UnitKind>("Тип", old?.Kind);
        int? parent = kind == UnitKind.Organization ? null : ReadId("ID родительского подразделения", old?.ParentId);
        int id = service.SaveUnit(new Unit { Id = old?.Id ?? 0, Name = name, Kind = kind, ParentId = parent });
        Done(id);
    }

    private void PositionsMenu() {
        ShowPositions();
        Console.WriteLine("1. Добавить\n2. Изменить\n3. Удалить\n0. Назад");
        switch (Read("Действие")) {
            case "1": EditPosition(null); break;
            case "2": EditPosition(Find(service.GetData().Positions, ReadId("ID штатной позиции"))); break;
            case "3": {
                int id = ReadId("ID штатной позиции");
                if (Confirm("Удалить штатную позицию? Позицию с историей удалить нельзя.")) { service.DeletePosition(id); Done(); }
                break;
            }
            case "0": break;
            default: Console.WriteLine("Неизвестная команда."); break;
        }
    }

    private void EditPosition(StaffPosition? old) {
        ShowUnits();
        int unit = ReadId("ID подразделения", old?.UnitId);
        string title = Required("Должность", old?.Title);
        bool manager = ReadBool("Руководящая позиция (да/нет)", old?.IsManager);
        decimal capacity = ReadDecimal("Количество ставок", old?.Capacity);
        decimal salary = ReadDecimal("Оклад за одну ставку, руб.", old?.Salary);
        int id = service.SavePosition(new StaffPosition {
            Id = old?.Id ?? 0, UnitId = unit, Title = title, IsManager = manager, Capacity = capacity, Salary = salary
        });
        Done(id);
    }

    private void EmployeesMenu() {
        ShowEmployees(new EmployeeFilter());
        Console.WriteLine("1. Добавить карточку\n2. Изменить карточку\n3. Удалить сотрудника и всю историю\n0. Назад");
        switch (Read("Действие")) {
            case "1": EditEmployee(null); break;
            case "2": EditEmployee(Find(service.GetData().Employees, ReadId("Табельный номер"))); break;
            case "3": {
                int id = ReadId("Табельный номер");
                var employee = Find(service.GetData().Employees, id);
                if (Confirm($"Удалить {employee.FullName} и ВСЮ историю его назначений без возможности восстановления?")) {
                    service.DeleteEmployee(id); Done();
                }
                break;
            }
            case "0": break;
            default: Console.WriteLine("Неизвестная команда."); break;
        }
    }

    private void EditEmployee(Employee? old) {
        string name = Required("ФИО", old?.FullName);
        DateTime birth = ReadDate("Дата рождения (дд.мм.гггг)", old?.BirthDate);
        string phone = Optional("Телефон", old?.Phone);
        string email = Optional("E-mail", old?.Email);
        int id = service.SaveEmployee(new Employee { Id = old?.Id ?? 0, FullName = name, BirthDate = birth, Phone = phone, Email = email });
        Done(id);
    }

    private void HrMenu() {
        Console.WriteLine("1. Приём / совмещение\n2. Перевод / изменение доли ставки\n3. Завершить одно назначение\n4. Уволить сотрудника со всех должностей\n5. История назначений\n0. Назад");
        switch (Read("Действие")) {
            case "1": {
                ShowEmployees(new());
                int employee = ReadId("Табельный номер");
                ShowPositions();
                int position = ReadId("ID штатной позиции");
                decimal fraction = ReadDecimal("Доля ставки");
                Done(service.Assign(employee, position, fraction));
                break;
            }
            case "2": {
                ShowAssignments(null, true);
                int assignment = ReadId("ID действующего назначения");
                ShowPositions();
                int position = ReadId("ID новой штатной позиции (можно ту же)");
                decimal fraction = ReadDecimal("Новая доля ставки");
                Done(service.Transfer(assignment, position, fraction));
                break;
            }
            case "3": {
                ShowAssignments(null, true);
                int assignment = ReadId("ID действующего назначения");
                if (Confirm("Завершить назначение и освободить ставку? История сохранится.")) { service.EndAssignment(assignment); Done(); }
                break;
            }
            case "4": {
                ShowEmployees(new() { Status = EmploymentStatus.Working });
                int employee = ReadId("Табельный номер");
                if (Confirm("Уволить сотрудника со всех должностей? Карточка и история сохранятся.")) { service.Dismiss(employee); Done(); }
                break;
            }
            case "5": ShowAssignments(ReadOptionalId("Табельный номер (Enter — все)"), false); break;
            case "0": break;
            default: Console.WriteLine("Неизвестная команда."); break;
        }
    }

    private void Search() {
        Console.WriteLine("Пустое значение фильтра — без ограничения.");
        var filter = new EmployeeFilter { Name = Read("Часть ФИО") };
        ShowUnits();
        filter.UnitId = ReadOptionalId("ID подразделения (Enter — любое)");
        filter.DirectionId = ReadOptionalId("ID направления (Enter — любое)");
        var units = service.GetData().Units;
        if (filter.UnitId is int unit) Find(units, unit);
        if (filter.DirectionId is int direction && Find(units, direction).Kind != UnitKind.Direction)
            throw new ArgumentException("Выбранное подразделение не является направлением.");
        filter.Position = Read("Часть названия должности");
        Console.WriteLine("Статус: 0 — все, 1 — работает, 2 — уволен, 3 — не принят");
        filter.Status = ReadEnum<EmploymentStatus>("Статус", EmploymentStatus.All);
        Console.WriteLine("Сортировка: 0 — ФИО, 1 — подразделение, 2 — зарплата");
        filter.Sort = ReadEnum<EmployeeSort>("Сортировка", EmployeeSort.FullName);
        filter.Descending = ReadBool("По убыванию (да/нет)", false);
        ShowEmployees(filter);
    }

    private void Import() {
        string path = Required("Путь к XML-файлу");
        if (!Confirm("Импорт ПОЛНОСТЬЮ ЗАМЕНИТ подразделения, штат, сотрудников и историю. Продолжить?")) return;
        xml.Import(path);
        Done();
    }
    private void Export() {
        string path = Required("Путь к XML-файлу");
        if (File.Exists(path) && !Confirm("Файл уже существует. Перезаписать?")) return;
        xml.Export(path);
        Console.WriteLine($"Экспортировано: {Path.GetFullPath(path)}");
    }

    private void ShowStructure() {
        var data = service.GetData();
        if (data.Units.Count == 0) { Empty(); return; }
        var children = data.Units.ToLookup(u => u.ParentId);
        var managers = data.Positions.Where(p => p.IsManager).ToDictionary(p => p.UnitId);
        var assignments = data.Assignments.Where(a => a.EndDate == null).ToLookup(a => a.PositionId);
        var employees = data.Employees.ToDictionary(e => e.Id);
        void Print(Unit unit, int depth) {
            string chief = "Руководящая позиция не создана";
            if (managers.TryGetValue(unit.Id, out var position)) {
                string names = string.Join(", ", assignments[position.Id].Select(a => employees[a.EmployeeId].FullName).Distinct());
                chief = $"{position.Title}: {(names.Length == 0 ? "вакансия" : names)}";
            }
            Console.WriteLine($"{new string(' ', depth * 2)}[{unit.Id}] {unit.Name} ({Kind(unit.Kind)}). {chief}");
            foreach (var child in children[unit.Id].OrderBy(u => u.Name)) Print(child, depth + 1);
        }
        foreach (var root in children[null]) Print(root, 0);
    }

    private void ShowUnits() {
        var units = service.GetData().Units;
        Console.WriteLine("\nПОДРАЗДЕЛЕНИЯ: ID | название | тип | ID родителя");
        foreach (var u in units) Console.WriteLine($"{u.Id} | {u.Name} | {Kind(u.Kind)} | {u.ParentId?.ToString() ?? "—"}");
        if (units.Count == 0) Empty();
    }
    private void ShowPositions() {
        var data = service.GetData();
        var units = data.Units.ToDictionary(u => u.Id);
        var used = data.Assignments.Where(a => a.EndDate == null).GroupBy(a => a.PositionId).ToDictionary(g => g.Key, g => g.Sum(a => a.Fraction));
        Console.WriteLine("\nШТАТ: ID | подразделение | должность | руководитель | ставок | занято | свободно | оклад, руб.");
        foreach (var p in data.Positions) {
            decimal busy = used.GetValueOrDefault(p.Id);
            Console.WriteLine($"{p.Id} | {units[p.UnitId].Name} | {p.Title} | {(p.IsManager ? "да" : "нет")} | {p.Capacity} | {busy} | {p.Capacity - busy} | {p.Salary:N2}");
        }
        if (data.Positions.Count == 0) Empty();
    }
    private void ShowEmployees(EmployeeFilter filter) {
        var rows = service.FindEmployees(filter);
        var people = service.GetData().Employees.ToDictionary(e => e.Id);
        Console.WriteLine("\nСОТРУДНИКИ: номер | ФИО | дата рождения | телефон | e-mail | подразделения | должности | зарплата, руб. | статус");
        foreach (var row in rows) {
            var person = people[row.Id];
            Console.WriteLine($"{row.Id} | {row.FullName} | {person.BirthDate:dd.MM.yyyy} | {person.Phone} | {person.Email} | {row.Departments} | {row.Positions} | {row.Salary:N2} | {Status(row.Status)}");
        }
        if (rows.Count == 0) Empty();
    }
    private void ShowAssignments(int? employeeId, bool activeOnly) {
        var data = service.GetData();
        if (employeeId is int id) Find(data.Employees, id);
        var people = data.Employees.ToDictionary(e => e.Id);
        var positions = data.Positions.ToDictionary(p => p.Id);
        var units = data.Units.ToDictionary(u => u.Id);
        var rows = data.Assignments.Where(a => (employeeId == null || a.EmployeeId == employeeId) && (!activeOnly || a.EndDate == null)).ToList();
        Console.WriteLine("\nНАЗНАЧЕНИЯ: ID | номер сотрудника / ФИО | позиция / подразделение / должность | доля | начало | окончание");
        foreach (var a in rows) {
            var p = positions[a.PositionId];
            Console.WriteLine($"{a.Id} | {a.EmployeeId} / {people[a.EmployeeId].FullName} | {p.Id} / {units[p.UnitId].Name} / {p.Title} | {a.Fraction} | {a.StartDate:dd.MM.yyyy} | {a.EndDate?.ToString("dd.MM.yyyy") ?? "действует"}");
        }
        if (rows.Count == 0) Empty();
    }

    private static string Read(string label, string? current = null) {
        Console.Write(current == null ? $"{label}: " : $"{label} [{current}] (Enter — оставить): ");
        string text = (Console.ReadLine() ?? throw new EndOfStreamException()).Trim();
        if (text.Equals("отмена", StringComparison.OrdinalIgnoreCase)) throw new OperationCanceledException();
        return text.Length == 0 && current != null ? current : text;
    }
    private static string Required(string label, string? current = null) {
        while (true) {
            var text = Read(label, current);
            if (text.Length > 0) return text;
            Console.WriteLine("Значение не может быть пустым.");
        }
    }
    private static string Optional(string label, string? current) {
        string text = Read(label + " (необязательно, '-' — очистить)", current);
        return text == "-" ? string.Empty : text;
    }
    private static int ReadId(string label, int? current = null) {
        while (true) {
            if (int.TryParse(Read(label, current?.ToString()), out var id) && id > 0) return id;
            Console.WriteLine("Введите положительный целый ID.");
        }
    }
    private static int? ReadOptionalId(string label) {
        while (true) {
            string text = Read(label);
            if (text.Length == 0) return null;
            if (int.TryParse(text, out var id) && id > 0) return id;
            Console.WriteLine("Введите положительный целый ID или оставьте поле пустым.");
        }
    }
    private static decimal ReadDecimal(string label, decimal? current = null) {
        while (true) {
            string text = Read(label, current?.ToString(CultureInfo.InvariantCulture)).Replace(',', '.');
            if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) && value > 0) return value;
            Console.WriteLine("Введите положительное число, например 0,5 или 50000.00.");
        }
    }
    private static DateTime ReadDate(string label, DateTime? current) {
        while (true) {
            if (DateTime.TryParseExact(Read(label, current?.ToString("dd.MM.yyyy")), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && date > DateTime.MinValue && date <= DateTime.Today) return date;
            Console.WriteLine("Введите существующую дату не позднее сегодняшней в формате дд.мм.гггг.");
        }
    }
    private static T ReadEnum<T>(string label, T? current = null) where T : struct, Enum {
        while (true) {
            var text = Read(label, current == null ? null : Convert.ToInt32(current.Value).ToString());
            if (int.TryParse(text, out var number) && Enum.IsDefined(typeof(T), number)) return (T)Enum.ToObject(typeof(T), number);
            Console.WriteLine("Выберите один из указанных номеров.");
        }
    }
    private static bool ReadBool(string label, bool? current = null) {
        while (true) {
            string text = Read(label, current == null ? null : current.Value ? "да" : "нет");
            if (text.Equals("да", StringComparison.OrdinalIgnoreCase)) return true;
            if (text.Equals("нет", StringComparison.OrdinalIgnoreCase)) return false;
            Console.WriteLine("Введите «да» или «нет».");
        }
    }
    private static bool Confirm(string message) {
        Console.WriteLine(message);
        bool result = Read("Для подтверждения введите «да», иначе отмена").Equals("да", StringComparison.OrdinalIgnoreCase);
        if (!result) Console.WriteLine("Действие отменено.");
        return result;
    }
    private static T Find<T>(List<T> items, int id) where T : class, IEntity => items.FirstOrDefault(x => x.Id == id)
        ?? throw new ArgumentException($"Объект с ID {id} не найден.");
    private static string Kind(UnitKind value) => value switch {
        UnitKind.Organization => "Организация", UnitKind.Direction => "Направление",
        UnitKind.Department => "Отдел", _ => "Отдел кадров"
    };
    private static string Status(EmploymentStatus value) => value switch {
        EmploymentStatus.Working => "Работает", EmploymentStatus.Dismissed => "Уволен", _ => "Не принят"
    };
    private static void Empty() => Console.WriteLine("Записей нет.");
    private static void Done(int? id = null) => Console.WriteLine(id == null ? "Выполнено." : $"Сохранено. ID: {id}.");
}
