using System.IO;
using NexPilot.Core;
using Xunit;

namespace NexPilot.Tests;

public sealed class BlenderKnowledgeTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=OjzyWGZms_0&t=10", "OjzyWGZms_0")]
    [InlineData("https://youtu.be/EcNYA7oengo?si=VkM3EnKG18hDZFZH", "EcNYA7oengo")]
    [InlineData("https://youtube.com/shorts/abcDEF12345", "abcDEF12345")]
    [InlineData("https://example.com/not-youtube", null)]
    public void ExtractYouTubeVideoId_ParsesSupportedUrls(string url, string? expected)
    {
        Assert.Equal(expected, BlenderKnowledgeStore.ExtractYouTubeVideoId(url));
    }

    [Fact]
    public void ParseSrtOrVtt_CleansTagsDeduplicatesAndPreservesTelugu()
    {
        var vtt = """
            WEBVTT
            Kind: captions
            Language: te

            1
            00:00:01.000 --> 00:00:04.000
            <c>చెక్క స్టూల్</c> కోసం ముందుగా <b>Bevel</b> వాడండి.

            2
            00:00:04.000 --> 00:00:07.000
            చెక్క స్టూల్ కోసం ముందుగా Bevel వాడండి.

            3
            00:00:07.000 --> 00:00:12.000
            Principled BSDF లో roughness 0.38 పెట్టండి.
            """;
        var segs = BlenderKnowledgeStore.ParseSrtOrVtt(vtt);
        Assert.Equal(2, segs.Count);
        Assert.Contains("చెక్క స్టూల్", segs[0].Text);
        Assert.DoesNotContain("<c>", segs[0].Text);
        Assert.Equal("00:00:01-00:00:04", segs[0].Timestamp);
    }

    [Fact]
    public void ImportSearchReimportAndRemove_WorkOffline()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"np-kb-{Guid.NewGuid():N}");
        try
        {
            var store = new BlenderKnowledgeStore(tmp);
            var s1 = store.ImportTranscript(
                "Wooden Furniture Tutorial",
                "youtube_captions",
                "https://youtu.be/test1111111",
                "Use Bevel modifier with 3 segments on the wooden stool seat and set Principled BSDF roughness to 0.38 for oak wood.",
                isSrtOrVtt: false);
            var s2 = store.ImportTranscript(
                "Audio Mixing Tips",
                "local_text",
                "audio.txt",
                "Normalize dialogue to -14 LUFS and duck background music.",
                isSrtOrVtt: false);

            var (sources, chunks) = store.GetCounts();
            Assert.Equal(2, sources);
            Assert.True(chunks >= 2);

            var hits = store.SearchRelevantChunks("wooden stool bevel wood", maxResults: 2);
            Assert.NotEmpty(hits);
            Assert.Equal(s1.Id, hits[0].SourceId);
            var ctx = BlenderKnowledgeStore.FormatPromptContext(hits);
            Assert.Contains("Wooden Furniture Tutorial", ctx);

            // Re-importing same sourceRef replaces cleanly without duplicates
            store.ImportTranscript("Wooden Furniture v2", "youtube_captions", "https://youtu.be/test1111111",
                "Add Subdivision Surface modifier level 2 on wooden chair legs.", isSrtOrVtt: false);
            Assert.Equal(2, store.GetCounts().Sources);

            var jsonlPath = Path.Combine(tmp, "blender_training.jsonl");
            int exported = store.ExportTrainingDatasetJsonl(jsonlPath);
            Assert.True(exported >= 2);
            var lines = File.ReadAllLines(jsonlPath);
            Assert.Equal(exported, lines.Length);
            Assert.Contains("\"instruction\"", lines[0]);

            Assert.True(store.RemoveSource(s2.Id));
            Assert.Single(store.ListSources());
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
