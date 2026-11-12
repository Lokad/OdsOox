using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Lokad.OdsOox;
using Lokad.OdsOox.Examples;

if (!typeof(IMemoryScope).IsAssignableTo(typeof(IMemoryBudget))
    || !typeof(IMemoryScope).IsAssignableTo(typeof(IDisposable))
    || !typeof(IMemoryReservation).IsAssignableTo(typeof(IDisposable)))
{
    throw new InvalidOperationException("The packaged memory ownership contract is incomplete.");
}

Console.WriteLine($"{typeof(IMemoryBudget).Assembly.GetName().Name}: {RuntimeInformation.FrameworkDescription}");

using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "typed.ods"));
using var output = new MemoryStream();
using var memory = new ExampleMemoryScope();
await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!input.CanRead || !output.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
{
    throw new InvalidOperationException("The packaged conversion did not honor caller ownership or cleanup.");
}
using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true))
{
    using var stream = (zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException("Missing worksheet.")).Open();
    var document = XDocument.Load(stream);
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    var cells = document.Descendants(s + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
    if (cells.Count != 6 || cells["A1"].Descendants(s + "t").Single().Value != "Hello 世界 🧮"
        || cells["B1"].Element(s + "v")?.Value != "42.125"
        || (string?)cells["C1"].Attribute("t") != "b" || cells["C1"].Element(s + "v")?.Value != "1"
        || cells.ContainsKey("D1") || (string?)cells["E1"].Attribute("t") != "inlineStr"
        || cells["E1"].Descendants(s + "t").Single().Value != ""
        || (string?)cells["F1"].Attribute("t") != "b" || cells["F1"].Element(s + "v")?.Value != "0"
        || cells["G1"].Element(s + "v")?.Value != "-0.000000000012345"
        || zip.GetEntry("[Content_Types].xml") is null || zip.GetEntry("xl/_rels/workbook.xml.rels") is null)
    {
        throw new InvalidDataException("The installed package failed the typed ODS conversion.");
    }
}
Console.WriteLine($"ODS -> XLSX: frozen typed fixture, blanks and empty strings verified; {output.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

sealed class RejectDiagnostics : IConversionDiagnosticSink
{
    public void Report(ConversionDiagnostic diagnostic) => throw new InvalidDataException(diagnostic.Message);
}
