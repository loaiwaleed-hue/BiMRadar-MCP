using System.Collections.Generic;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Safety
{
    /// <summary>
    /// Handles Revit failures raised while one of our transactions commits, so no failure dialog can block Revit's thread.
    /// Warnings are removed (no dialog) and recorded; errors and document corruption roll the transaction back.
    /// The decision itself lives in Shared (FailureCollector); this class only reads what Revit reports.
    /// </summary>
    internal sealed class WriteFailuresPreprocessor : IFailuresPreprocessor
    {
        private readonly FailureCollector _collector;

        internal WriteFailuresPreprocessor(FailureCollector collector) { _collector = collector; }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            bool rollBack = false;
            IList<FailureMessageAccessor> messages = failuresAccessor.GetFailureMessages();
            foreach (FailureMessageAccessor m in messages)
            {
                FailureKind kind = KindOf(m.GetSeverity());

                var ids = new List<long>();
                foreach (ElementId id in m.GetFailingElementIds()) { ids.Add(ElementResolver.ValueOf(id)); }

                FailureDecision decision = _collector.Record(kind, m.GetDescriptionText(), ids);
                if (decision == FailureDecision.DeleteWarning) { failuresAccessor.DeleteWarning(m); }
                else if (decision == FailureDecision.RollBack) { rollBack = true; }
            }
            return rollBack ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }

        private static FailureKind KindOf(FailureSeverity s)
        {
            switch (s)
            {
                case FailureSeverity.Warning: return FailureKind.Warning;
                case FailureSeverity.Error: return FailureKind.Error;
                case FailureSeverity.DocumentCorruption: return FailureKind.DocumentCorruption;
                default: return FailureKind.None;
            }
        }
    }
}
