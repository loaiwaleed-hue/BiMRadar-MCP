using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.ExportTools
{
    /// <summary>Exports one schedule to CSV (Revit's own schedule export) or XLSX (the table as Revit shows it, written by <see cref="XlsxWriter"/>).</summary>
    internal sealed class ExportSchedule : ExportTool
    {
        private const int MaxCells = 500000;   // the table is read on Revit's API thread, inside the request timeout

        private sealed class State
        {
            internal ElementId ScheduleId;
            internal bool Csv;
            internal string FileName;
            internal bool Replace;             // only then may an existing file be replaced
        }

        private sealed class Table
        {
            internal List<IList<string>> Rows = new List<IList<string>>();
            internal int HeaderRows;
            internal int Columns;
        }

        public override string Name { get { return "export_schedule"; } }

        public override string Description
        {
            get
            {
                return "Exports ONE schedule to a CSV or XLSX file. schedule_id is the schedule view (default: the active view, which must then be a schedule). "
                     + "format is xlsx (default; the values as Revit shows them, header row frozen with an autofilter, plain numbers stored as numbers) or csv (Revit's own schedule export, comma separated). "
                     + "file_name is optional (default: the schedule's name). Files go into folder (default %USERPROFILE%\\Documents\\BIMRadar\\Exports\\<timestamp>, new for every call). "
                     + "An existing file is NEVER replaced unless overwrite=true AND the switch '" + Switches.ExportOverwrite + "' is on in " + Switches.Where + "; overwriting cannot be undone. "
                     + "dry_run (default true) returns the plan with the row and column counts only. The result has path, rows (without headings), columns and elapsedMs. Does not change the model. "
                     + "Example: {\"schedule_id\":4001,\"format\":\"xlsx\",\"dry_run\":false}.";
            }
        }

        protected override Dictionary<string, object> ToolProperties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object>
            {
                { "schedule_id", Schema.IdValue("The schedule view to export (default: the active view, if it is a schedule).") },
                { "format", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "xlsx", "csv" } }, { "default", "xlsx" }, { "description", "File format." } } },
                { "file_name", Schema.Str("File name without extension (default: the schedule's name).") }
            };
        }

        protected override ExportJob Prepare(Document doc, Dictionary<string, object> args)
        {
            string format = (Arg.Text(args, "format", false) ?? "xlsx").ToLowerInvariant();
            if (format != "csv" && format != "xlsx") { throw new RpcException(ErrorCodes.InvalidParams, "'format' must be xlsx or csv."); }

            ViewSchedule schedule;
            IdRef? id = Arg.Id(args, "schedule_id", false);
            if (id.HasValue)
            {
                schedule = ElementResolver.Find(doc, id.Value) as ViewSchedule;
                if (schedule == null) { throw new RpcException(ErrorCodes.InvalidParams, "'schedule_id' " + id.Value + " is not a schedule view. list_views shows the schedules."); }
            }
            else
            {
                schedule = doc.ActiveView as ViewSchedule;
                if (schedule == null) { throw new RpcException(ErrorCodes.InvalidParams, "The active view is not a schedule; pass 'schedule_id' (list_views shows the schedules)."); }
            }
            if (schedule.IsTemplate) { throw new RpcException(ErrorCodes.InvalidParams, "'" + schedule.Name + "' is a view template, not a schedule with data."); }
            if (schedule.IsTitleblockRevisionSchedule) { throw new RpcException(ErrorCodes.InvalidParams, "'" + schedule.Name + "' is the revision table of a titleblock and cannot be exported."); }

            var st = new State
            {
                ScheduleId = schedule.Id,
                Csv = format == "csv",
                Replace = Arg.Flag(args, "overwrite", false) && SafetyService.Settings().AllowExportOverwrite
            };
            st.FileName = ExportPlanner.SanitizeFileName(Arg.Text(args, "file_name", false) ?? schedule.Name, "BIMRadar-schedule") + "." + format;
            var job = new ExportJob { State = st, FilePattern = "*." + format };
            job.FileNames.Add(st.FileName);

            TableSectionData body = schedule.GetTableData().GetSectionData(SectionType.Body);
            int columns = body.NumberOfColumns;
            if (columns == 0) { throw new RpcException(ErrorCodes.InvalidParams, "Schedule '" + schedule.Name + "' has no visible columns."); }
            if ((long)columns * body.NumberOfRows > MaxCells)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Schedule '" + schedule.Name + "' is too large (" + body.NumberOfRows + " rows x " + columns + " columns, at most " + MaxCells + " cells). Filter the schedule or split it.");
            }
            job.Info["schedule"] = schedule.Name;
            job.Info["scheduleId"] = Ids.Of(schedule.Id);
            job.Info["format"] = format;
            job.Info["rows"] = body.NumberOfRows - HeadingRows(schedule, body);
            job.Info["columns"] = columns;
            return job;
        }

        protected override bool Perform(Document doc, ExportJob job, string folder)
        {
            var clock = Stopwatch.StartNew();
            var st = (State)job.State;
            var schedule = (ViewSchedule)doc.GetElement(st.ScheduleId);
            string target = Path.Combine(folder, st.FileName);

            Table table = Read(schedule);
            if (st.Csv) { WriteCsv(schedule, target, st.Replace); }
            else
            {
                // built in memory first: a failure never leaves half a workbook behind
                using (var memory = new MemoryStream())
                {
                    XlsxWriter.Write(memory, schedule.Name, table.Rows, table.HeaderRows);
                    using (var file = new FileStream(target, st.Replace ? FileMode.Create : FileMode.CreateNew, FileAccess.Write))
                    {
                        memory.WriteTo(file);
                    }
                }
            }

            job.Info["path"] = target;
            job.Info["rows"] = table.Rows.Count - table.HeaderRows;
            job.Info["columns"] = table.Columns;
            job.Info["elapsedMs"] = clock.ElapsedMilliseconds;
            return true;
        }

        /// <summary>Revit writes into an empty temporary folder first, so it can never replace a file of the user's by itself.</summary>
        private static void WriteCsv(ViewSchedule schedule, string target, bool replace)
        {
            string temp = Path.Combine(Path.GetTempPath(), "BIMRadar", "Mcp", "schedules", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                var options = new ViewScheduleExportOptions();
                options.Title = false;
                options.ColumnHeaders = ExportColumnHeaders.OneRow;
                options.HeadersFootersBlanks = true;
                options.FieldDelimiter = ",";
                options.TextQualifier = ExportTextQualifier.DoubleQuote;
                schedule.Export(temp, "schedule.csv", options);

                string[] made = Directory.GetFiles(temp);
                if (made.Length != 1) { throw new InvalidOperationException("Revit's schedule export wrote " + made.Length + " files instead of one."); }
                File.Copy(made[0], target, replace);
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch (Exception) { }
            }
        }

        /// <summary>How many rows at the top of the body section are column headings (0 when the schedule hides them).</summary>
        private static int HeadingRows(ViewSchedule schedule, TableSectionData body)
        {
            if (!schedule.Definition.ShowHeaders || body.NumberOfRows == 0) { return 0; }
            var spans = new List<CellSpan>();
            int row = body.FirstRowNumber;
            for (int c = body.FirstColumnNumber; c < body.FirstColumnNumber + body.NumberOfColumns; c++)
            {
                try
                {
                    TableMergedCell m = body.GetMergedCell(row, c);
                    spans.Add(new CellSpan(m.Bottom - row + 1, m.Right - c + 1));
                }
                catch (Exception) { spans.Add(new CellSpan(1, 1)); }   // only the frozen row moves; the data is complete either way
            }
            return ScheduleHeadings.HeaderRows(spans, body.NumberOfRows);
        }

        /// <summary>Column headings and body as Revit shows them.</summary>
        private static Table Read(ViewSchedule schedule)
        {
            TableSectionData body = schedule.GetTableData().GetSectionData(SectionType.Body);
            var table = new Table { Columns = body.NumberOfColumns, HeaderRows = HeadingRows(schedule, body) };
            if (table.HeaderRows == 0)
            {
                // the schedule hides its headings: take them from the fields, so the file still has a header row
                var headings = new List<string>();
                ScheduleDefinition definition = schedule.Definition;
                for (int i = 0; i < definition.GetFieldCount(); i++)
                {
                    ScheduleField field = definition.GetField(i);
                    if (!field.IsHidden) { headings.Add(field.ColumnHeading); }
                }
                if (headings.Count != table.Columns)
                {
                    headings.Clear();
                    for (int i = 1; i <= table.Columns; i++) { headings.Add("Column " + i); }
                }
                table.Rows.Add(headings);
                table.HeaderRows = 1;
            }
            for (int r = body.FirstRowNumber; r < body.FirstRowNumber + body.NumberOfRows; r++)
            {
                var cells = new List<string>(table.Columns);
                for (int c = body.FirstColumnNumber; c < body.FirstColumnNumber + table.Columns; c++)
                {
                    cells.Add(schedule.GetCellText(SectionType.Body, r, c));
                }
                table.Rows.Add(cells);
            }
            return table;
        }
    }
}
