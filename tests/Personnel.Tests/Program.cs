using Personnel.Cli;
using Personnel.Data;
using Personnel.Models;
using Personnel.Repositories;
using Personnel.Services;

var cases = new (string Name, Action<Fixture> Run)[] {
    ("CLI отменяет удаление сотрудника", f => {
        string output = RunMenu(f, "4", "3", f.Employee.ToString(), "нет", "0");
        Equal(true, output.Contains("Действие отменено"));
        Equal(1, f.Service.GetData().Employees.Count);
    }),
    ("CLI отменяет импорт без чтения файла", f => {
        string output = RunMenu(f, "7", "missing.xml", "нет", "0");
        Equal(true, output.Contains("Действие отменено"));
        Equal(4, f.Service.GetData().Units.Count);
    }),
    ("CLI обрабатывает неверную команду, отмену поля и EOF", f => {
        string output = RunMenu(f, "неверная команда", "2", "1", "отмена");
        Equal(true, output.Contains("Неизвестная команда"));
        Equal(true, output.Contains("Действие отменено"));
        Equal(true, output.Contains("Ввод завершён"));
        Equal(4, f.Service.GetData().Units.Count);
    }),
    ("Экспорт не может перезаписать рабочую БД", f => {
        Reject(() => new XmlService(f.Service).Export(f.DatabasePath));
        Equal(1, f.Service.GetData().Employees.Count);
    }),
    ("Пустая организация проходит фильтры без ошибки", f => {
        f.Service.ReplaceData(new OrganizationData());
        Equal(0, f.Service.FindEmployees(new()).Count);
    }),
    ("Карточка без назначений видна как не принятая", f => {
        Equal(1, f.Service.FindEmployees(new() { Status = EmploymentStatus.NotHired }).Count);
        Equal(0m, f.Service.FindEmployees(new()).Single().Salary);
    }),
    ("Мусор после корневого XML не изменяет БД", f => {
        var xml = new XmlService(f.Service);
        xml.Export(f.XmlPath);
        File.AppendAllText(f.XmlPath, "<SecondRoot/>");
        Reject(() => xml.Import(f.XmlPath));
        Equal(1, f.Service.GetData().Employees.Count);
    }),
    ("Импорт с превышением ставок отклоняется целиком", f => {
        f.Service.Assign(f.Employee, f.Position, 0.5m);
        var data = f.Service.GetData();
        data.Assignments[0] = data.Assignments[0] with { Fraction = 2 };
        Reject(() => f.Service.ReplaceData(data));
        Equal(0.5m, f.Service.GetData().Assignments.Single().Fraction);
    }),
    ("Повторный запуск применяет миграцию один раз", f => {
        new DatabaseContext(f.DatabasePath).InitializeDatabase();
        Equal(4, f.Service.GetData().Units.Count);
    }),
    ("Руководителем отдела не могут быть два сотрудника", f => {
        int position = f.Service.SavePosition(new StaffPosition { UnitId = f.Department, Title = "Начальник", IsManager = true, Capacity = 1, Salary = 90000 });
        f.Service.Assign(f.Employee, position, 0.5m);
        Reject(() => f.Service.Assign(f.AddEmployee("Другой начальник"), position, 0.5m));
    }),
    ("Редактирование сотрудника сохраняет назначение", f => {
        f.Service.Assign(f.Employee, f.Position, 0.5m);
        var employee = f.Service.GetData().Employees.Single();
        f.Service.SaveEmployee(employee with { FullName = "Новое ФИО" });
        Equal("Новое ФИО", f.Service.GetData().Employees.Single().FullName);
        Equal(1, f.Service.GetData().Assignments.Count);
    }),
    ("Повторный приём сохраняет историю увольнения", f => {
        f.Service.Assign(f.Employee, f.Position, 1);
        f.Service.Dismiss(f.Employee);
        f.Service.Assign(f.Employee, f.Position, 0.25m);
        Equal(2, f.Service.GetData().Assignments.Count);
        Equal(1, f.Service.FindEmployees(new() { Status = EmploymentStatus.Working }).Count);
    }),
    ("Завершение одной должности сохраняет остальные", f => {
        int first = f.Service.Assign(f.Employee, f.Position, 0.5m);
        f.Service.Assign(f.Employee, f.Position, 0.25m);
        f.Service.EndAssignment(first);
        Equal(1, f.Service.GetData().Assignments.Count(a => a.EndDate == null));
        Equal(12500m, f.Service.FindEmployees(new()).Single().Salary);
    }),
    ("Структура сохраняется между подключениями", f => {
        var service = new PersonnelService(new OrganizationRepository(new DatabaseContext(f.DatabasePath)));
        Equal(4, service.GetData().Units.Count);
    }),
    ("Отдел кадров подчиняется только гендиректору", f =>
        Reject(() => f.Service.SaveUnit(new Unit { Name = "Кадры", Kind = UnitKind.HumanResources, ParentId = f.Direction }))),
    ("Циклическое подчинение отклоняется", f => {
        var root = f.Service.GetData().Units.Single(u => u.Id == f.Root);
        Reject(() => f.Service.SaveUnit(root with { ParentId = f.Department }));
    }),
    ("Дробное совмещение учитывает зарплату", f => {
        f.Service.Assign(f.Employee, f.Position, 0.5m);
        var extra = f.Service.SavePosition(new StaffPosition { UnitId = f.Hr, Title = "Кадровик", Capacity = 1, Salary = 20000 });
        f.Service.Assign(f.Employee, extra, 0.25m);
        Equal(30000m, f.Service.FindEmployees(new()).Single().Salary);
    }),
    ("Превышение ставок отклоняется", f => {
        f.Service.Assign(f.Employee, f.Position, 0.75m);
        var other = f.AddEmployee("Петров Пётр");
        Reject(() => f.Service.Assign(other, f.Position, 0.5m));
        Equal(1, f.Service.GetData().Assignments.Count);
    }),
    ("Нулевая ставка отклоняется", f => Reject(() => f.Service.Assign(f.Employee, f.Position, 0))),
    ("Отрицательный оклад отклоняется", f => {
        var position = f.Service.GetData().Positions.Single(p => p.Id == f.Position);
        Reject(() => f.Service.SavePosition(position with { Salary = -1 }));
    }),
    ("Нельзя сократить занятые ставки", f => {
        f.Service.Assign(f.Employee, f.Position, 0.75m);
        var position = f.Service.GetData().Positions.Single(p => p.Id == f.Position);
        Reject(() => f.Service.SavePosition(position with { Capacity = 0.5m }));
        Equal(1m, f.Service.GetData().Positions.Single().Capacity);
    }),
    ("Перевод сохраняет историю", f => {
        int old = f.Service.Assign(f.Employee, f.Position, 1);
        int target = f.Service.SavePosition(new StaffPosition { UnitId = f.Hr, Title = "Кадровик", Capacity = 1, Salary = 40000 });
        f.Service.Transfer(old, target, 0.5m);
        var data = f.Service.GetData();
        Equal(2, data.Assignments.Count);
        Equal(0.5m, data.Assignments.Single(a => a.EndDate == null).Fraction);
        Equal(true, data.Assignments.Single(a => a.Id == old).EndDate != null);
    }),
    ("Неудачный перевод не освобождает прежнюю ставку", f => {
        int old = f.Service.Assign(f.Employee, f.Position, 1);
        int target = f.Service.SavePosition(new StaffPosition { UnitId = f.Hr, Title = "Кадровик", Capacity = 0.5m, Salary = 40000 });
        Reject(() => f.Service.Transfer(old, target, 1));
        Equal(null, f.Service.GetData().Assignments.Single().EndDate);
    }),
    ("Увольнение закрывает все совмещаемые назначения", f => {
        f.Service.Assign(f.Employee, f.Position, 0.5m);
        f.Service.Assign(f.Employee, f.Position, 0.25m);
        f.Service.Dismiss(f.Employee);
        Equal(2, f.Service.GetData().Assignments.Count(a => a.EndDate != null));
        Equal(1, f.Service.FindEmployees(new() { Status = EmploymentStatus.Dismissed }).Count);
        f.Service.Assign(f.AddEmployee("Петров Пётр"), f.Position, 1);
    }),
    ("Удаление сотрудника стирает всю историю", f => {
        f.Service.Assign(f.Employee, f.Position, 1);
        f.Service.Dismiss(f.Employee);
        f.Service.DeleteEmployee(f.Employee);
        Equal(0, f.Service.GetData().Employees.Count);
        Equal(0, f.Service.GetData().Assignments.Count);
    }),
    ("Штатную позицию с историей нельзя удалить", f => {
        f.Service.Assign(f.Employee, f.Position, 1);
        f.Service.Dismiss(f.Employee);
        Reject(() => f.Service.DeletePosition(f.Position));
    }),
    ("XML восстанавливает все данные и историю", f => {
        f.Service.Assign(f.Employee, f.Position, 0.25m);
        f.Service.Dismiss(f.Employee);
        var xml = new XmlService(f.Service);
        xml.Export(f.XmlPath);
        f.Service.DeleteEmployee(f.Employee);
        xml.Import(f.XmlPath);
        Equal(1, f.Service.GetData().Employees.Count);
        Equal(1, f.Service.GetData().Assignments.Count);
        Equal(0.25m, f.Service.GetData().Assignments.Single().Fraction);
    }),
    ("Импорт заменяет данные, а не добавляет", f => {
        var xml = new XmlService(f.Service);
        xml.Export(f.XmlPath);
        f.AddEmployee("Лишний сотрудник");
        xml.Import(f.XmlPath);
        Equal(1, f.Service.GetData().Employees.Count);
    }),
    ("Ошибочный XML не изменяет БД", f => {
        File.WriteAllText(f.XmlPath, "<OrganizationData><broken></OrganizationData>");
        Reject(() => new XmlService(f.Service).Import(f.XmlPath));
        Equal(1, f.Service.GetData().Employees.Count);
    }),
    ("Импорт с неверной ссылкой не изменяет БД", f => {
        var data = f.Service.GetData();
        data.Positions[0] = data.Positions[0] with { UnitId = 999 };
        Reject(() => f.Service.ReplaceData(data));
        Equal(f.Department, f.Service.GetData().Positions.Single().UnitId);
    }),
    ("Дубликаты идентификаторов в импорте отклоняются", f => {
        var data = f.Service.GetData();
        data.Employees.Add(data.Employees[0] with { FullName = "Другой" });
        Reject(() => f.Service.ReplaceData(data));
        Equal(1, f.Service.GetData().Employees.Count);
    }),
    ("Фильтры сочетаются, зарплата сортируется численно", f => {
        f.Service.Assign(f.Employee, f.Position, 0.25m);
        int other = f.AddEmployee("Петров Пётр");
        f.Service.Assign(other, f.Position, 0.5m);
        var rows = f.Service.FindEmployees(new() { DirectionId = f.Direction, Position = "инженер", Status = EmploymentStatus.Working, Sort = EmployeeSort.Salary, Descending = true });
        Equal(2, rows.Count);
        Equal("Петров Пётр", rows[0].FullName);
        Equal(1, f.Service.FindEmployees(new() { Name = "ИВАН", UnitId = f.Department }).Count);
    }),
    ("Руководителю нельзя создать несколько ставок", f => Reject(() =>
        f.Service.SavePosition(new StaffPosition { UnitId = f.Department, Title = "Начальник", IsManager = true, Capacity = 2, Salary = 100000 }))),
    ("Отдел нельзя переместить под организацию напрямую", f => {
        var unit = f.Service.GetData().Units.Single(u => u.Id == f.Department);
        Reject(() => f.Service.SaveUnit(unit with { ParentId = f.Root }));
    }),
    ("Редактирование и удаление свободных объектов", f => {
        var p = f.Service.GetData().Positions.Single();
        f.Service.SavePosition(p with { Title = "Старший инженер" });
        Equal("Старший инженер", f.Service.GetData().Positions.Single().Title);
        f.Service.DeletePosition(p.Id);
        f.Service.DeleteUnit(f.Department);
        Equal(3, f.Service.GetData().Units.Count);
    })
};
int failed = 0;
foreach (var test in cases) {
    using var fixture = new Fixture();
    try { test.Run(fixture); Console.WriteLine($"PASS {test.Name}"); }
    catch (Exception error) { failed++; Console.WriteLine($"FAIL {test.Name}: {error}"); }
}
Console.WriteLine($"Всего: {cases.Length}; успешно: {cases.Length - failed}; ошибок: {failed}");
return failed == 0 ? 0 : 1;

static string RunMenu(Fixture fixture, params string[] lines) {
    var input = Console.In;
    var output = Console.Out;
    using var writer = new StringWriter();
    try {
        Console.SetIn(new StringReader(string.Join("\n", lines) + "\n"));
        Console.SetOut(writer);
        new ConsoleMenu(fixture.Service, new XmlService(fixture.Service)).Run();
        return writer.ToString();
    } finally {
        Console.SetIn(input);
        Console.SetOut(output);
    }
}

static void Equal<T>(T expected, T actual) {
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Ожидалось: {expected}; получено: {actual}");
}
static void Reject(Action action) {
    try { action(); }
    catch (ArgumentException) { return; }
    catch (InvalidDataException) { return; }
    throw new Exception("Операция должна быть отклонена.");
}

sealed class Fixture : IDisposable {
    private readonly string directory = Path.Combine(Path.GetTempPath(), "personnel-test-" + Guid.NewGuid());
    public string DatabasePath => Path.Combine(directory, "test.db");
    public string XmlPath => Path.Combine(directory, "exchange.xml");
    public PersonnelService Service { get; }
    public int Root { get; }
    public int Direction { get; }
    public int Department { get; }
    public int Hr { get; }
    public int Employee { get; }
    public int Position { get; }
    public Fixture() {
        Directory.CreateDirectory(directory);
        var context = new DatabaseContext(DatabasePath);
        context.InitializeDatabase();
        Service = new PersonnelService(new OrganizationRepository(context));
        Root = Service.SaveUnit(new Unit { Name = "Организация", Kind = UnitKind.Organization });
        Direction = Service.SaveUnit(new Unit { Name = "Техническое", Kind = UnitKind.Direction, ParentId = Root });
        Department = Service.SaveUnit(new Unit { Name = "Разработка", Kind = UnitKind.Department, ParentId = Direction });
        Hr = Service.SaveUnit(new Unit { Name = "Отдел кадров", Kind = UnitKind.HumanResources, ParentId = Root });
        Employee = AddEmployee("Иванов Иван");
        Position = Service.SavePosition(new StaffPosition { UnitId = Department, Title = "Инженер", Capacity = 1, Salary = 50000 });
    }
    public int AddEmployee(string name) => Service.SaveEmployee(new Employee {
        FullName = name, BirthDate = new DateTime(1990, 1, 1), Email = "test@example.org", Phone = "+7 999 123-45-67"
    });
    public void Dispose() {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(directory, true);
    }
}
