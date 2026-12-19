namespace Personnel.Models;

public enum EmploymentStatus { All, Working, Dismissed, NotHired }
public enum EmployeeSort { FullName, Department, Salary }

public class EmployeeFilter {
    public string Name { get; set; } = string.Empty;
    public int? UnitId { get; set; }
    public int? DirectionId { get; set; }
    public string Position { get; set; } = string.Empty;
    public EmploymentStatus Status { get; set; }
    public EmployeeSort Sort { get; set; }
    public bool Descending { get; set; }
}

public record EmployeeRow(int Id, string FullName, string Departments, string Positions,
    decimal Salary, EmploymentStatus Status);
