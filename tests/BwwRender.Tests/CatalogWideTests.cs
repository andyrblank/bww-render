using System.Xml.Linq;

namespace BwwRender.Tests;

/// <summary>
/// Every file of the real catalog parses without throwing, writes well-formed MEI in every form and builds a timeline.
/// Runs only when <c>BWW_CATALOG_DIR</c> is set.
/// </summary>
public class CatalogWideTests
{
    [CatalogFact]
    public void Every_catalog_file_parses_and_writes_well_formed_mei()
    {
        var failures = new List<string>();
        var count = 0;
        foreach (var path in Catalog.AllFiles)
        {
            var text = BwwText.Decode(File.ReadAllBytes(path), out _);
            if (text is null) continue;
            count++;
            try
            {
                var tune = BwwParser.Parse(text).Tune;
                foreach (var options in new[]
                         {
                             new MeiOptions { Letters = true, EncodedBreaks = true, Header = true },
                             new MeiOptions { Letters = true, EncodedBreaks = false, Header = true },
                             new MeiOptions { Letters = false, EncodedBreaks = true, Header = true },
                         })
                {
                    XDocument.Parse(MeiWriter.Write(tune, options));
                }

                Timeline.Build(tune);
                BarCheck.Run(tune);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failures.Add($"{Path.GetRelativePath(Catalog.Dir!, path)}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Assert.True(count > 0, "no readable .bww files under BWW_CATALOG_DIR");
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(20)));
    }
}
