using ClassBridge.Client.Services;
using ClosedXML.Excel;

namespace ClassBridge.Services;

public static class AcademicWorkbook
{
    public static byte[] Create(AcademicReport report)
    {
        using var book = new XLWorkbook();
        var students = Sheet("Students", "Code", "Student", "Average", "Homework", "Quizzes passed", "Quizzes failed", "Status");
        var results = Sheet("Results", "Code", "Student", "Type", "Assessment", "Submitted", "Score", "Maximum", "Percent", "Pass mark", "Outcome");
        int row = 4, detail = 4;
        foreach (var s in report.Rows)
        {
            students.Cell(row, 1).Value = s.Code;
            students.Cell(row, 2).Value = s.Name;
            if (s.Average is decimal average) Percent(students.Cell(row, 3), average);
            students.Cell(row, 4).Value = s.Homework;
            students.Cell(row, 5).Value = s.Passed;
            students.Cell(row, 6).Value = s.Failed;
            students.Cell(row++, 7).Value = s.Status;
            foreach (var r in s.Results)
            {
                results.Cell(detail, 1).Value = s.Code;
                results.Cell(detail, 2).Value = s.Name;
                results.Cell(detail, 3).Value = r.Kind;
                results.Cell(detail, 4).Value = r.Title;
                results.Cell(detail, 5).Value = WorkspaceTime.ToLocal(r.Submitted, report.Zone);
                results.Cell(detail, 5).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
                results.Cell(detail, 6).Value = r.Score;
                results.Cell(detail, 7).Value = r.Maximum;
                Percent(results.Cell(detail, 8), r.Percent);
                if (r.PassMark is decimal mark) Percent(results.Cell(detail, 9), mark);
                results.Cell(detail++, 10).Value = r.Outcome;
            }
        }
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();

        static void Percent(IXLCell cell, decimal value)
        {
            cell.Value = value / 100m;
            cell.Style.NumberFormat.Format = "0.0%";
        }

        IXLWorksheet Sheet(string name, params string[] fields)
        {
            var sheet = book.AddWorksheet(name);
            sheet.Cell(1, 1).Value = $"{report.Workspace} · {report.Group} · {report.Period} · {report.Zone}";
            sheet.Cell(2, 1).Value = $"Quiz results: {report.Passed} passed, {report.Failed} failed. Best attempt per quiz within the period.";
            for (int i = 0; i < fields.Length; i++)
            {
                sheet.Cell(3, i + 1).Value = fields[i];
                sheet.Column(i + 1).Width = fields[i] is "Student" or "Assessment" ? 34 : 21;
            }
            var header = sheet.Range(3, 1, 3, fields.Length);
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#203959");
            header.Style.Font.FontColor = XLColor.White;
            header.Style.Font.Bold = true;
            sheet.SheetView.FreezeRows(3);
            return sheet;
        }
    }
}
