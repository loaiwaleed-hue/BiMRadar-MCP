using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using BIMRadar.Mcp.Navisworks.Pure;
using Autodesk.Navisworks.Api;
using Application = Autodesk.Navisworks.Api.Application;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// The pictures of the clash report: item 1 red, item 2 green, the rest grey and see-through, close to the clash point.
    /// Only temporary colours. The user's view and selection are put back by <see cref="End"/>. The image is asked for
    /// by name, so that a host without it gives a report without pictures. Main thread only.
    /// </summary>
    internal sealed class NavisCamera : IPictureCamera<ModelItem>
    {
        private const int Width = 1120, Height = 700;
        private const long Quality = 80L;
        /// <summary>The first pictures (the most important clashes) are full size; the others smaller, so that the file stays usable.</summary>
        private const int FullPictures = 300, SmallWidth = 640, SmallHeight = 400;
        private int _taken;
        /// <summary>Half of what the picture shows around the clash, in metres.</summary>
        private const double Near = 1.2, Far = 5;

        private readonly Document _doc;
        private readonly Func<bool> _sameDocument;
        private NavisModel _model;
        private NavisViewpointStore _views;
        private object _view;
        private List<ModelItem> _selection;
        private ModelItemCollection _previous;

        internal NavisCamera(Document doc, Func<bool> sameDocument)
        {
            _doc = doc;
            _sameDocument = sameDocument;
        }

        public void Begin()
        {
            _model = new NavisModel(_doc);
            _views = new NavisViewpointStore(_doc);
            _view = _views.CaptureView();
            _selection = new List<ModelItem>(_model.Selection);
            NavisFocus.Grey(_doc, NavisFocus.Collection(_model.Roots));
        }

        public byte[] Take(ModelItem first, ModelItem second, double[] point)
        {
            var red = new List<ModelItem>();
            var green = new List<ModelItem>();
            if (first != null) { red.Add(first); }
            if (second != null) { green.Add(second); }
            var shown = new List<ModelItem>(red);
            shown.AddRange(green);

            if (_previous != null) { NavisFocus.Grey(_doc, _previous); }
            _previous = NavisFocus.Collection(shown); // set first: a failure half way is greyed next time
            NavisFocus.Highlight(_doc, NavisFocus.Collection(red), NavisFocus.Collection(green));
            if (point == null || !Close(first, second, point)) { NavisFocus.Focus(_doc, _model, shown); }
            _model.Select(new List<ModelItem>()); // the selection colour would hide the red and green

            Type type = typeof(Application).Assembly.GetType("Autodesk.Navisworks.Api.ImageGenerationStyle", true);
            // The API asks for a yes/no after the size and does not say what it is; Autodesk's own answers pass true.
            object image = LooseCall.Invoke(LooseCall.Get(_doc, "ActiveView"), "GenerateImage", Enum.Parse(type, "Scene"), Width, Height, true);
            var bitmap = image as Image;
            if (bitmap == null) { throw new InvalidOperationException("GenerateImage gave no picture."); }
            using (bitmap)
            {
                if (++_taken <= FullPictures) { return Jpeg(bitmap); }
                using (var small = new Bitmap(bitmap, SmallWidth, SmallHeight)) { return Jpeg(small); }
            }
        }

        /// <summary>The clash point in the middle, as near as the smaller element allows. False when it cannot be done.</summary>
        private bool Close(ModelItem first, ModelItem second, double[] point)
        {
            double? mm = LengthUnits.ToMillimetres(_doc.Units.ToString());
            if (!mm.HasValue) { return false; }
            double metre = 1000 / mm.Value, one = Size(first), two = Size(second);
            // A slab or a ceiling hides what it clashes with: then it is a little see-through itself.
            if (first != null && second != null && Math.Max(one, two) > 4 * Math.Min(one, two))
            {
                NavisFocus.Transparent(_doc, NavisFocus.Collection(new[] { one > two ? first : second }), 0.4);
            }
            double small = first == null ? two : second == null ? one : Math.Min(one, two);
            double half = Math.Max(Near * metre, Math.Min(Far * metre, small * 0.6));
            return NavisFocus.At(_doc, point[0] * metre, point[1] * metre, point[2] * metre, half);
        }

        /// <summary>The diagonal of the box around the item.</summary>
        private static double Size(ModelItem item)
        {
            double[] b = item == null ? null : new NavisShapes().Box(item);
            return b == null ? 0 : Math.Sqrt((b[3] - b[0]) * (b[3] - b[0]) + (b[4] - b[1]) * (b[4] - b[1]) + (b[5] - b[2]) * (b[5] - b[2]));
        }

        private static byte[] Jpeg(Image image)
        {
            foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
            {
                if (codec.FormatID != ImageFormat.Jpeg.Guid) { continue; }
                using (var stream = new MemoryStream())
                using (var options = new EncoderParameters(1))
                {
                    options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Quality);
                    image.Save(stream, codec, options);
                    return stream.ToArray();
                }
            }
            throw new InvalidOperationException("This PC cannot write JPEG pictures.");
        }

        public void End()
        {
            // Another model: nothing of the old one must be put into it.
            if (_model == null || !_sameDocument()) { return; }
            var problems = new List<string>();
            Try(problems, () => LooseCall.Invoke(_doc.Models, "ResetAllTemporaryMaterials"));
            Try(problems, () => { if (_selection != null) { _model.Select(_selection); } });
            Try(problems, () => { if (_view != null) { _views.RestoreView(_view); } });
            if (problems.Count > 0) { throw new InvalidOperationException(string.Join(" ", problems.ToArray())); }
        }

        private static void Try(List<string> problems, Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Clash report pictures: " + ex);
                problems.Add(ex.Message);
            }
        }
    }
}
