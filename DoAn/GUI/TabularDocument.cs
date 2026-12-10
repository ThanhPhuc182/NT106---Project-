using PharmacyUi;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;

namespace PharmacyClient.GUI
{
    internal sealed class TabularDocument
    {
        private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace Relationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace PackageRelationship = "http://schemas.openxmlformats.org/package/2006/relationships";
        private static readonly XNamespace Content = "http://schemas.openxmlformats.org/package/2006/content-types";
        private readonly string title;
        public string Subtitle { get; }
        private readonly string[] columns;
        private readonly IReadOnlyList<string[]> rows;
        private readonly int[] numeric;

        public TabularDocument(string title, string subtitle, string[] columns, IReadOnlyList<string[]> rows, params int[] numeric)
        { this.title = title; Subtitle = subtitle; this.columns = columns; this.rows = rows; this.numeric = numeric; }

        public void Print(IWin32Window owner)
        {
            using (var document = PrintPages(new[] { this }))
            using (var dialog = new PrintDialog { Document = document, UseEXDialog = true })
                if (dialog.ShowDialog(owner) == DialogResult.OK) document.Print();
        }

        public void Pdf(IWin32Window owner, string fileName, params TabularDocument[] other)
        {
            using (var dialog = new SaveFileDialog { Filter = "Tài liệu PDF (*.pdf)|*.pdf", FileName = fileName + ".pdf" })
            {
                if (dialog.ShowDialog(owner) == DialogResult.OK)
                    SavePdf(dialog.FileName, new[] { this }.Concat(other).ToArray());
            }
        }

        internal static void SavePdf(string path, TabularDocument[] sections)
        {
            if (GlobalFontSettings.FontResolver == null) GlobalFontSettings.FontResolver = new WindowsFontResolver();
            var titleFont = new XFont("Pharmacy", 18, XFontStyle.Bold);
            var heading = new XFont("Pharmacy", 9, XFontStyle.Bold);
            var body = new XFont("Pharmacy", 9);
            var accent = new XSolidBrush(XColor.FromArgb(27, 72, 76));
            var alternate = new XSolidBrush(XColor.FromArgb(240, 246, 246));
            using (var document = new PdfDocument())
            {
                document.Info.Title = sections[0].title;
                foreach (var section in sections)
                {
                    int line = 0;
                    do
                    {
                        var page = document.AddPage();
                        page.Size = PdfSharp.PageSize.A4;
                        using (var graphics = XGraphics.FromPdfPage(page))
                        {
                            const double margin = 44, rowHeight = 24;
                            double pageWidth = page.Width.Point, pageHeight = page.Height.Point;
                            double available = pageWidth - 2 * margin;
                            graphics.DrawString(Fit(graphics, section.title, titleFont, available), titleFont, accent, new XPoint(margin, 61));
                            graphics.DrawString(Fit(graphics, section.Subtitle, body, available), body, XBrushes.Black, new XPoint(margin, 84));
                            double width = available / section.columns.Length;
                            double y = 103;
                            graphics.DrawRectangle(accent, margin, y, available, rowHeight);
                            for (int column = 0; column < section.columns.Length; column++)
                                graphics.DrawString(Fit(graphics, section.columns[column], heading, width - 12), heading, XBrushes.White,
                                    new XPoint(margin + column * width + 6, y + 15));
                            y += rowHeight;
                            while (line < section.rows.Count && y + rowHeight < pageHeight - margin)
                            {
                                if (line % 2 == 0) graphics.DrawRectangle(alternate, margin, y, available, rowHeight);
                                for (int column = 0; column < section.columns.Length; column++)
                                    graphics.DrawString(Fit(graphics, section.rows[line][column] ?? "", body, width - 12), body, XBrushes.Black,
                                        new XPoint(margin + column * width + 6, y + 15));
                                line++;
                                y += rowHeight;
                            }
                            graphics.DrawString(document.PageCount.ToString(CultureInfo.InvariantCulture), body, accent, new XPoint(pageWidth - margin, pageHeight - 24));
                        }
                    } while (line < section.rows.Count);
                }
                document.Save(path);
            }
        }

        private static string Fit(XGraphics graphics, string value, XFont font, double width)
        {
            value = value.Replace('\r', ' ').Replace('\n', ' ');
            if (graphics.MeasureString(value, font).Width <= width) return value;
            while (value.Length > 0 && graphics.MeasureString(value + "…", font).Width > width)
                value = value.Substring(0, value.Length - 1);
            return value + "…";
        }

        private sealed class WindowsFontResolver : IFontResolver
        {
            public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
                new FontResolverInfo(isBold ? "segoeuib.ttf" : "segoeui.ttf");

            public byte[] GetFont(string faceName) =>
                File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), faceName));
        }

        private static PrintDocument PrintPages(TabularDocument[] sections)
        {
            var document = new PrintDocument { DocumentName = sections[0].title };
            int section = 0, line = 0;
            document.BeginPrint += (s, e) => { section = 0; line = 0; };
            document.PrintPage += (s, e) =>
            {
                var current = sections[section];
                var area = e.MarginBounds;
                float y = area.Top;
                using (var titleFont = new Font("Segoe UI", 18, FontStyle.Bold))
                using (var body = new Font("Segoe UI", 10))
                using (var header = new Font("Segoe UI", 10, FontStyle.Bold))
                using (var format = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                using (var accent = new SolidBrush(Theme.Teal))
                using (var alternate = new SolidBrush(Theme.Paper))
                {
                    e.Graphics.DrawString(current.title, titleFont, accent, new RectangleF(area.Left, y, area.Width, 34), format);
                    y += 40;
                    e.Graphics.DrawString(current.Subtitle, body, Brushes.Black, new RectangleF(area.Left, y, area.Width, 43), format);
                    y += 48;
                    float width = (float)area.Width / current.columns.Length;
                    e.Graphics.FillRectangle(accent, area.Left, y, area.Width, 34);
                    for (int col = 0; col < current.columns.Length; col++)
                        e.Graphics.DrawString(current.columns[col], header, Brushes.White, new RectangleF(area.Left + width * col + 4, y + 3, width - 7, 31), format);
                    y += 34;
                    while (line < current.rows.Count && y + 36 <= area.Bottom)
                    {
                        if (line % 2 == 0) e.Graphics.FillRectangle(alternate, area.Left, y, area.Width, 36);
                        for (int col = 0; col < current.columns.Length; col++)
                            e.Graphics.DrawString(current.rows[line][col] ?? "", body, Brushes.Black,
                                new RectangleF(area.Left + width * col + 4, y + 3, width - 7, 33), format);
                        line++;
                        y += 36;
                    }
                }
                if (line >= current.rows.Count) { section++; line = 0; }
                e.HasMorePages = section < sections.Length;
            };
            return document;
        }

        public static void Excel(IWin32Window owner, params TabularDocument[] sections)
        {
            using (var dialog = new SaveFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", FileName = "BaoCaoNhaThuoc.xlsx" })
                if (dialog.ShowDialog(owner) == DialogResult.OK) SaveWorkbook(dialog.FileName, sections);
        }

        internal static void SaveWorkbook(string path, TabularDocument[] sections)
        {
            using (var stream = File.Create(path))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                Put(archive, "[Content_Types].xml", new XElement(Content + "Types",
                    new XElement(Content + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                    new XElement(Content + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                    Override("/xl/workbook.xml", "spreadsheetml.sheet.main"),
                    sections.Select((s, i) => Override("/xl/worksheets/sheet" + (i + 1) + ".xml", "spreadsheetml.worksheet"))));
                Put(archive, "_rels/.rels", new XElement(PackageRelationship + "Relationships", Link(1, "officeDocument", "xl/workbook.xml")));
                Put(archive, "xl/workbook.xml", new XElement(Sheet + "workbook", new XAttribute(XNamespace.Xmlns + "r", Relationship),
                    new XElement(Sheet + "sheets", sections.Select((s, i) => new XElement(Sheet + "sheet",
                        new XAttribute("name", s.title), new XAttribute("sheetId", i + 1), new XAttribute(Relationship + "id", "rId" + (i + 1)))))));
                Put(archive, "xl/_rels/workbook.xml.rels", new XElement(PackageRelationship + "Relationships",
                    sections.Select((s, i) => Link(i + 1, "worksheet", "worksheets/sheet" + (i + 1) + ".xml"))));
                for (int i = 0; i < sections.Length; i++)
                {
                    var section = sections[i];
                    Put(archive, "xl/worksheets/sheet" + (i + 1) + ".xml", new XElement(Sheet + "worksheet",
                        new XElement(Sheet + "cols", new XElement(Sheet + "col", new XAttribute("min", 1),
                            new XAttribute("max", section.columns.Length), new XAttribute("width", 26), new XAttribute("customWidth", 1))),
                        new XElement(Sheet + "sheetData", XmlRow(new[] { section.Subtitle }, Array.Empty<int>()),
                            XmlRow(section.columns, Array.Empty<int>()), section.rows.Select(row => XmlRow(row, section.numeric)))));
                }
            }
        }

        private static XElement Override(string path, string type) => new XElement(Content + "Override", new XAttribute("PartName", path),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument." + type + "+xml"));
        private static XElement Link(int id, string type, string target) => new XElement(PackageRelationship + "Relationship",
            new XAttribute("Id", "rId" + id), new XAttribute("Type", Relationship.NamespaceName + "/" + type), new XAttribute("Target", target));
        private static XElement XmlRow(string[] values, int[] numeric) => new XElement(Sheet + "row", values.Select((value, i) =>
            numeric.Contains(i) && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number)
                ? new XElement(Sheet + "c", new XElement(Sheet + "v", number))
                : new XElement(Sheet + "c", new XAttribute("t", "inlineStr"), new XElement(Sheet + "is",
                    new XElement(Sheet + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value ?? "")))));
        private static void Put(ZipArchive archive, string name, XElement contents)
        {
            using (var stream = archive.CreateEntry(name).Open())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) contents.Save(writer);
        }
    }
}
