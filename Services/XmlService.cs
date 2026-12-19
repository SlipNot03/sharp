using System.Text;
using System.Xml;
using System.Xml.Serialization;
using Personnel.Models;

namespace Personnel.Services;

public class XmlService(PersonnelService service) {
    private static readonly XmlSerializer Serializer = new(typeof(OrganizationData));

    public void Export(string path) {
        string target = Path.GetFullPath(path);
        string database = Path.GetFullPath(service.DatabasePath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string resolved = File.Exists(target) ? new FileInfo(target).ResolveLinkTarget(true)?.FullName ?? target : target;
        string resolvedDatabase = new FileInfo(database).ResolveLinkTarget(true)?.FullName ?? database;
        if (new[] { "", "-wal", "-shm", "-journal" }.Any(suffix =>
            target.Equals(database + suffix, comparison) || resolved.Equals(resolvedDatabase + suffix, comparison)))
            throw new ArgumentException("Нельзя экспортировать XML поверх рабочей БД или её служебных файлов.");
        var data = service.GetData();
        string temporary = Path.Combine(Path.GetDirectoryName(target)!, $".personnel-{Guid.NewGuid():N}.tmp");
        try {
            var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
            using (var writer = XmlWriter.Create(temporary, settings)) Serializer.Serialize(writer, data);
            File.Move(temporary, target, overwrite: true);
        } finally {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public void Import(string path) {
        try {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(path, settings);
            var data = Serializer.Deserialize(reader) as OrganizationData
                ?? throw new InvalidDataException("XML не содержит данные организации.");
            // Проверяем и хвост файла: второй корень или мусор не должны быть проигнорированы.
            while (reader.Read()) { }
            service.ReplaceData(data);
        } catch (InvalidOperationException error) {
            throw new InvalidDataException("Не удалось прочитать XML: проверьте структуру, числа и даты.", error);
        } catch (XmlException error) {
            throw new InvalidDataException("Некорректный XML-файл.", error);
        }
    }
}
