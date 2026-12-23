// Declarations only (see the project file). Signatures and their verification status: docs/verification/N1c.md.
using System;

namespace Autodesk.Navisworks.Api.Clash
{
    public static class DocumentExtensions
    {
        public static DocumentClash GetClash(this Document document) { throw null; }
    }

    public class DocumentClash
    {
        private DocumentClash() { }
        public DocumentClashTests TestsData { get { throw null; } }
    }

    public class DocumentClashTests
    {
        private DocumentClashTests() { }
        public SavedItemCollection Tests { get { throw null; } }
        public void TestsRunTest(ClashTest test) { throw null; }
        public void TestsEditResultStatus(IClashResult result, ClashResultStatus status) { throw null; }
        public void TestsEditResultAssignedTo(IClashResult result, string assignedTo) { throw null; }
        public void TestsEditResultComments(IClashResult result, CommentCollection comments) { throw null; }
        public void TestsAddCopy(GroupItem parent, SavedItem item) { throw null; }
        public void TestsAddCopy(ClashTest test) { throw null; }
        public void TestsEditTestFromCopy(ClashTest test, ClashTest newValues) { throw null; }
        public void TestsMove(GroupItem oldParent, int oldIndex, GroupItem newParent, int newIndex) { throw null; }
    }

    // Read with ToString() and written with Enum.Parse, so no member values are compiled in from here.
    public enum ClashResultStatus { }
    public enum ClashTestStatus { }
    public enum ClashTestType { }

    public class ClashSelection
    {
        private ClashSelection() { }
        public Selection Selection { get { throw null; } }
        public bool SelfIntersect { get { throw null; } set { throw null; } }
    }

    public interface IClashResult { }

    public class ClashTest : GroupItem
    {
        public ClashTest() { }
        public ClashTestType TestType { get { throw null; } set { throw null; } }
        public double Tolerance { get { throw null; } set { throw null; } }
        public ClashSelection SelectionA { get { throw null; } }
        public ClashSelection SelectionB { get { throw null; } }
        public ClashTestStatus Status { get { throw null; } }
        public DateTime? LastRun { get { throw null; } }
    }

    public class ClashResultGroup : GroupItem, IClashResult
    {
        public ClashResultGroup() { }
    }

    public class ClashResult : SavedItem, IClashResult
    {
        private ClashResult() { }
        public ClashResultStatus Status { get { throw null; } }
        public double Distance { get { throw null; } }
        public Point3D Center { get { throw null; } }
        public ModelItem Item1 { get { throw null; } }
        public ModelItem Item2 { get { throw null; } }
        public string AssignedTo { get { throw null; } }
        public string ApprovedBy { get { throw null; } }
        public DateTime? CreatedTime { get { throw null; } }
    }
}
