using System.Globalization;
using System.IO.Compression;
using System.Xml;

namespace Omini.Telephony;

/// <summary>Đọc trang tính đầu tiên của tệp .xlsx thành bảng chuỗi (không cần thư viện ngoài).</summary>
public static class Xlsx
{
    const string Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static (string Sheet, List<List<string>> Rows) Read(Stream stream, int maxRows, int maxCols)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        XmlDocument Load(string path)
        {
            var e = zip.GetEntry(path) ?? throw new KeyNotFoundException(path);
            if (e.Length > 300L * 1024 * 1024) throw new InvalidDataException("Tệp quá lớn");
            var doc = new XmlDocument { XmlResolver = null };
            using var s = e.Open();
            using var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            doc.Load(r);
            return doc;
        }
        var nm = new XmlNamespaceManager(new NameTable());
        nm.AddNamespace("m", Ns);
        nm.AddNamespace("r", RelNs);
        nm.AddNamespace("pr", "http://schemas.openxmlformats.org/package/2006/relationships");

        // trang tính đầu tiên theo workbook.xml
        var sheetName = "Sheet1";
        var sheetPath = "xl/worksheets/sheet1.xml";
        try
        {
            var wb = Load("xl/workbook.xml");
            var first = wb.SelectSingleNode("//m:sheets/m:sheet", nm) as XmlElement;
            if (first is not null)
            {
                sheetName = first.GetAttribute("name");
                var rid = first.GetAttribute("id", RelNs);
                var rels = Load("xl/_rels/workbook.xml.rels");
                if (rels.SelectSingleNode($"//pr:Relationship[@Id='{rid}']", nm) is XmlElement rel)
                {
                    var t = rel.GetAttribute("Target").TrimStart('/');
                    sheetPath = t.StartsWith("xl/") ? t : "xl/" + t;
                }
            }
        }
        catch (KeyNotFoundException) { }

        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is not null)
            foreach (XmlNode si in Load("xl/sharedStrings.xml").SelectNodes("//m:si", nm)!)
                shared.Add(string.Concat(si.SelectNodes(".//m:t", nm)!.Cast<XmlNode>().Where(t => t.ParentNode?.LocalName != "rPh").Select(t => t.InnerText)));

        // kiểu hiển thị ngày (styles.xml) → đổi số sê-ri Excel sang dd/MM/yyyy
        var dateStyles = new HashSet<int>();
        if (zip.GetEntry("xl/styles.xml") is not null)
        {
            var st = Load("xl/styles.xml");
            var custom = new Dictionary<int, string>();
            foreach (XmlElement f in st.SelectNodes("//m:numFmts/m:numFmt", nm)!)
                if (int.TryParse(f.GetAttribute("numFmtId"), out var fid)) custom[fid] = f.GetAttribute("formatCode");
            var i = 0;
            foreach (XmlElement xf in st.SelectNodes("//m:cellXfs/m:xf", nm)!)
            {
                if (int.TryParse(xf.GetAttribute("numFmtId"), out var id) && IsDateFmt(id, custom.GetValueOrDefault(id))) dateStyles.Add(i);
                i++;
            }
        }

        var rows = new List<List<string>>();
        foreach (XmlElement row in Load(sheetPath).SelectNodes("//m:sheetData/m:row", nm)!)
        {
            if (rows.Count >= maxRows) break;
            var cells = new List<string>();
            var next = 0;
            foreach (XmlElement c in row.SelectNodes("m:c", nm)!)
            {
                var idx = Col(c.GetAttribute("r"));
                if (idx < 0) idx = next;
                if (idx >= maxCols) continue;
                while (cells.Count < idx) cells.Add("");
                var t = c.GetAttribute("t");
                var v = c.SelectSingleNode("m:v", nm)?.InnerText ?? "";
                var val = t switch
                {
                    "s" => int.TryParse(v, out var i) && i >= 0 && i < shared.Count ? shared[i] : "",
                    "inlineStr" => string.Concat(c.SelectNodes(".//m:t", nm)!.Cast<XmlNode>().Select(x => x.InnerText)),
                    "b" => v == "1" ? "TRUE" : "FALSE",
                    "str" or "e" => v,
                    _ => int.TryParse(c.GetAttribute("s"), out var si) && dateStyles.Contains(si) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial > 0 && serial < 2958466
                        ? DateTime.FromOADate(serial).ToString(serial % 1 == 0 ? "dd/MM/yyyy" : "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
                        : Num(v),
                };
                cells.Add(val.Trim());
                next = idx + 1;
            }
            if (cells.Any(x => x != "")) rows.Add(cells);
        }
        return (sheetName, rows);
    }

    /// <summary>Số nguyên lớn (số điện thoại, CIF) không hiện dạng 9.01E+8.</summary>
    static string Num(string v)
    {
        if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return v;
        return Math.Abs(d % 1) < 1e-9 && Math.Abs(d) < 1e15 ? ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture) : d.ToString("0.##########", CultureInfo.InvariantCulture);
    }

    static bool IsDateFmt(int id, string? code)
    {
        if (id is >= 14 and <= 22 or >= 45 and <= 47 or >= 27 and <= 36 or >= 50 and <= 58) return true;
        if (string.IsNullOrEmpty(code)) return false;
        var plain = System.Text.RegularExpressions.Regex.Replace(code, @"""[^""]*""|\[[^\]]*\]|\\.", "");
        return plain.IndexOfAny(['d', 'D', 'y', 'Y']) >= 0 || (plain.Contains('m') && !plain.Contains('0') && !plain.Contains('#'));
    }

    static int Col(string r)
    {
        var n = 0; var any = false;
        foreach (var ch in r)
        {
            if (ch is >= 'A' and <= 'Z') { n = n * 26 + (ch - 'A' + 1); any = true; }
            else break;
        }
        return any ? n - 1 : -1;
    }
}
