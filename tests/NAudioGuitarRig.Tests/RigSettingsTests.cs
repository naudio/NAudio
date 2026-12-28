using System;
using System.IO;
using System.Text.Json;
using NAudioGuitarRig.Engine;
using NUnit.Framework;

namespace NAudioGuitarRig.Tests;

[TestFixture]
public class RigSettingsTests
{
    private string folder = "";

    [SetUp]
    public void SetUp() => folder = Path.Combine(Path.GetTempPath(), "NAudioGuitarRig-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    [Test]
    public void SettingsSurviveARoundTrip()
    {
        var path = Path.Combine(folder, "settings.json");
        var settings = new RigSettings("Some ASIO Driver", 2, 64);
        settings.Save(path);
        Assert.That(RigSettings.Load(path), Is.EqualTo(settings));
    }

    [Test]
    public void TheBoardIsRememberedAndOlderFilesStillLoad()
    {
        var path = Path.Combine(folder, "settings.json");
        var settings = new RigSettings("Some ASIO Driver", 2, 64, 3f, -12f, RigPreset.BuiltIn[2]);
        settings.Save(path);
        Assert.That(JsonSerializer.Serialize(RigSettings.Load(path)), Is.EqualTo(JsonSerializer.Serialize(settings)));

        File.WriteAllText(path, """{"Driver":"Some ASIO Driver","InputNumber":2,"BufferFrames":64}""");
        Assert.That(RigSettings.Load(path), Is.EqualTo(new RigSettings("Some ASIO Driver", 2, 64)));
    }

    [Test]
    public void MissingOrDamagedSettingsGiveTheDefaults()
    {
        var path = Path.Combine(folder, "settings.json");
        Assert.That(RigSettings.Load(path), Is.EqualTo(new RigSettings()));
        Directory.CreateDirectory(folder);
        foreach (var text in new[] { "", "null", "{ \"Driver\": " })
        {
            File.WriteAllText(path, text);
            Assert.That(RigSettings.Load(path), Is.EqualTo(new RigSettings()), $"'{text}'");
        }
    }
}
