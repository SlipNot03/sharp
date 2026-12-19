using System.Xml.Serialization;

namespace Personnel.Models;

public interface IEntity { int Id { get; set; } }
public enum UnitKind { Organization, Direction, Department, HumanResources }

public record Unit : IEntity {
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public UnitKind Kind { get; set; }
    public int? ParentId { get; set; }
}

public record Employee : IEntity {
    public int Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    [XmlElement(DataType = "date")]
    public DateTime BirthDate { get; set; }
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}

public record StaffPosition : IEntity {
    public int Id { get; set; }
    public int UnitId { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool IsManager { get; set; }
    public decimal Capacity { get; set; }
    public decimal Salary { get; set; }
}

public record Assignment : IEntity {
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public int PositionId { get; set; }
    public decimal Fraction { get; set; }
    [XmlElement(DataType = "date")]
    public DateTime StartDate { get; set; }
    [XmlElement(DataType = "date", IsNullable = true)]
    public DateTime? EndDate { get; set; }
}

public class OrganizationData {
    public int Version { get; set; } = 1;
    public List<Unit> Units { get; set; } = [];
    public List<Employee> Employees { get; set; } = [];
    public List<StaffPosition> Positions { get; set; } = [];
    public List<Assignment> Assignments { get; set; } = [];
    [XmlIgnore] public int NextUnitId { get; set; } = 1;
    [XmlIgnore] public int NextEmployeeId { get; set; } = 1;
    [XmlIgnore] public int NextPositionId { get; set; } = 1;
    [XmlIgnore] public int NextAssignmentId { get; set; } = 1;
}
