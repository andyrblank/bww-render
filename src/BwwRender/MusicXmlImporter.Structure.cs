using System.Xml.Linq;

namespace BwwRender;

public static partial class MusicXmlImporter
{
    private sealed partial class PartConverter
    {
        private readonly record struct XmlNotePosition(int FirstNote, int LastNote, int EventStart, int EventEnd);

        private static bool IsCelticPipes4(Part part)
        {
            var root = part.Measures.FirstOrDefault()?.Body.Document?.Root;
            return Children(Element(Element(root, "identification"), "encoding"), "software")
                .Any(software => software.Value.TrimStart().StartsWith("CelticPipes 4", StringComparison.OrdinalIgnoreCase));
        }

        private bool IsEmptyCelticLayoutBar(Bar bar) => _celticPipes4
            && !Children(bar.Input.Body, "note").Any() && !Children(bar.Input.Body, "forward").Any();

        private void CarryLayoutBarControls(Bar bar)
        {
            Warn(bar, "Skipped an empty Celtic Pipes layout measure.");
            _breakBefore = bar.Input.BreakBefore;
            _startMeter = bar.Meter;
            _startRepeat |= bar.RepeatStart;
            _startEnding ??= bar.Ending;
            if (_bars.Count == 0) return;
            var previous = _bars[^1];
            previous.CloseEnding |= bar.CloseEnding;
            if (previous.Right == "!" && bar.Right != "!") previous.Right = bar.Right;
        }

        private void RestoreCelticEndings(Bar bar, List<XmlNotePosition> positions)
        {
            // The exporter writes these directions after the notes. Its index counts XML note
            // elements, including grace notes and rests, from one within the current measure.
            var insertions = new List<(int EventIndex, int XmlNote, string Token)>();
            foreach (var direction in Children(bar.Input.Body, "direction"))
            {
                foreach (var type in Children(direction, "direction-type"))
                {
                    var marker = Value(type, "other-direction");
                    if (!marker.StartsWith("{m;", StringComparison.Ordinal) || !marker.EndsWith('}')) continue;
                    var fields = marker[3..^1].Split(',');
                    if (fields is not [("first" or "second"), ("start" or "stop"), _, _, ..]) continue;

                    var noteIndex = Integer(fields[2]);
                    var position = positions.Find(p => noteIndex >= p.FirstNote && noteIndex <= p.LastNote);
                    if (position.FirstNote == 0)
                    {
                        Warn(bar, "Skipped a Celtic Pipes ending marker without an imported note at its position.");
                        continue;
                    }

                    var start = fields[1] == "start";
                    var variant = fields[3] is "" or "0" ? "" : fields[3];
                    if (start && (variant.Length > 2 || variant.Any(c => c is < '1' or > '9')))
                    {
                        Warn(bar, "Skipped a Celtic Pipes ending marker with an unsupported alternate label.");
                        continue;
                    }

                    var eventIndex = start ? position.EventStart : position.EventEnd;
                    // A standard MusicXML measure-start or measure-end marker already represents this placement.
                    if (start && eventIndex == 0 && bar.Ending is not null
                        || !start && eventIndex == bar.Events.Count && bar.CloseEnding)
                        continue;
                    var token = start ? (fields[0] == "first" ? "'1" : "'2") + variant : "_'";
                    insertions.Add((eventIndex, noteIndex, token));
                }
            }

            foreach (var group in insertions.GroupBy(m => m.EventIndex).OrderByDescending(g => g.Key))
                bar.Events.InsertRange(group.Key, group.OrderBy(m => m.XmlNote).Select(m => new Direction(m.Token)));
        }
    }
}
