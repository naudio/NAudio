
using System;
using System.IO;

using NUnit.Framework;

#pragma warning disable CA1001 // Using MemoryStream as a field - created and disposed of by the test runner

namespace NAudio.Core.Tests.Utils;

/// <summary>
/// Various tests verifying the conversion and stream writing routines provided by the <see cref="AudioUtils"/> class.
/// </summary>
[TestFixture]
public class AudioUtilsTests
{
    private MemoryStream stream;

    [OneTimeSetUp]
    public void Setup()
    {
        stream = new(30);
    }

    [OneTimeTearDown]
    public void Destroy()
    {
        stream.Dispose();
    }

    // Tests verifying common 24-bit sample de/encoding cases:
    // They are not exhaustive but they cover most of the cases,
    // and the VerifyThat24BitPcmDeEncodesCorrectlyBig/LittleEndian
    // tests cover a range of possible values without checking
    // all of them, because that wastes valueable CPU time.

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(-1)]
    [TestCase(8388607)]
    [TestCase(-8388608)]
    [TestCase(8388607 / 2)]
    [TestCase(-8388608 / 2)]
    public void VerifyThat24BitPcmDeEncodesCorrectlyBigEndianCommonCases(int valueToTest) => AssertSampleValue(
        new(AudioUtils.Write24BitPcmSampleBigEndian),
        new(AudioUtils.Read24BitPcmSampleBigEndian),
        valueToTest
    );

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(-1)]
    [TestCase(8388607)]
    [TestCase(-8388608)]
    [TestCase(8388607 / 2)]
    [TestCase(-8388608 / 2)]
    public void VerifyThat24BitPcmDeEncodesCorrectlyLittleEndianCommonCases(int valueToTest) => AssertSampleValue(
        new(AudioUtils.Write24BitPcmSampleLittleEndian),
        new(AudioUtils.Read24BitPcmSampleLittleEndian),
        valueToTest
    );

    [Test]
    public void VerifyThat24BitPcmDeEncodesCorrectlyBigEndian()
    {
        var writer = new Action<Stream, int>(AudioUtils.Write24BitPcmSampleBigEndian);
        var reader = new Func<Stream, int>(AudioUtils.Read24BitPcmSampleBigEndian);
        for (int sampleValue = -8388608; sampleValue <= 8388608; sampleValue += 50)
        {
            AssertSampleValue(writer, reader, sampleValue);
        }
    }

    [Test]
    public void VerifyThat24BitPcmDeEncodesCorrectlyLittleEndian()
    {
        var writer = new Action<Stream, int>(AudioUtils.Write24BitPcmSampleLittleEndian);
        var reader = new Func<Stream, int>(AudioUtils.Read24BitPcmSampleLittleEndian);
        for (int sampleValue = -8388608; sampleValue <= 8388608; sampleValue += 50)
        {
            AssertSampleValue(writer, reader, sampleValue);
        }
    }

    // Tests verifying sample conversions and whether the mappings they do are correct.

    [TestCase(0f, 0)]
    [TestCase(1f, int.MaxValue)]
    [TestCase(0.5f, 1073741823)]
    [TestCase(-1f, int.MinValue)]
    [TestCase(-0.5f, -1073741823)]
    public void VerifyThatFloatTo32BitPcmConvertsValuesCorrectly(float inputValue, int outputValue)
    {
        Assert.That(
            AudioUtils.ConvertFloatTo32BitPcm(inputValue),
            Is.EqualTo(outputValue)
        );
    }

    [TestCase(0f, 0)]
    [TestCase(0.5f, 8388607 / 2)]
    [TestCase(-0.5f, -8388607 / 2)]
    [TestCase(1f, AudioUtils.Max24BitPcmSampleValue)]
    [TestCase(-1f, AudioUtils.Min24BitPcmSampleValue)]
    public void VerifyThatFloatTo24BitPcmConvertsValuesCorrectly(float inputValue, int outputValue)
    {
        Assert.That(
            AudioUtils.ConvertFloatTo24BitPcm(inputValue),
            Is.EqualTo(outputValue)
        );
    }

    [TestCase(0f, 0)]
    [TestCase(0.5f, 32767 / 2)]
    [TestCase(-0.5f, -32767 / 2)]
    [TestCase(1f, short.MaxValue)]
    [TestCase(-1f, short.MinValue)]
    public void VerifyThatFloatTo16BitPcmConvertsValuesCorrectly(float inputValue, short outputValue)
    {
        Assert.That(
            AudioUtils.ConvertFloatTo16BitPcm(inputValue),
            Is.EqualTo(outputValue)
        );
    }

    [TestCase(0, 0f)]
    [TestCase(32767 / 2, 0.5f)]
    [TestCase(-32767 / 2, -0.5f)]
    [TestCase(short.MaxValue, 1f)]
    [TestCase(short.MinValue, -1f)]
    public void VerifyThat16BitPcmToFloatConvertsValuesCorrectly(short inputValue, float outputValue)
    {
        Assert.That(
            AudioUtils.ConvertPcm16BitTo32BitFloat(inputValue),
            Is.EqualTo(outputValue).Within(0.0001f)
        );
    }

    [TestCase(0, 0f)]
    [TestCase(8388607 / 2, 0.5f)]
    [TestCase(-8388607 / 2, -0.5f)]
    [TestCase(AudioUtils.Max24BitPcmSampleValue, 1f)]
    [TestCase(AudioUtils.Min24BitPcmSampleValue, -1f)]
    public void VerifyThat24BitPcmToFloatConvertsValuesCorrectly(int inputValue, float outputValue)
    {
        Assert.That(
            AudioUtils.ConvertPcm24BitTo32BitFloat(inputValue),
            Is.EqualTo(outputValue).Within(0.0001f)
        );
    }

    [TestCase(0, 0f)]
    [TestCase(int.MaxValue, 1f)]
    [TestCase(1073741823, 0.5f)]
    [TestCase(int.MinValue, -1f)]
    [TestCase(-1073741823, -0.5f)]
    public void VerifyThat32BitPcmToFloatConvertsValuesCorrectly(int inputValue, float outputValue)
    {
        Assert.That(
            AudioUtils.ConvertPcm32BitTo32BitFloat(inputValue),
            Is.EqualTo(outputValue).Within(0.0001f)
        );
    }

    [TestCase(1, 256)]
    [TestCase((short)0, 0)]
    [TestCase(32767 / 2, 4194048)]
    [TestCase(-32767 / 2, -4194048)]
    [TestCase(short.MinValue, AudioUtils.Min24BitPcmSampleValue)]
    [TestCase(short.MaxValue, AudioUtils.Max24BitPcmSampleValue)]
    public void VerifyThat16BitPcmTo24BitPcmConvertsValuesCorrectly(short inputValue, int outputValue)
    {
        Assert.That(
            AudioUtils.ConvertPcm16BitTo24BitPcm(inputValue),
            Is.EqualTo(outputValue)
        );
    }

    private void AssertSampleValue(Action<Stream, int> writer, Func<Stream, int> reader, int value)
    {
        stream.SetLength(0L);
        writer.Invoke(stream, value);
        stream.Position = 0L;
        Assert.That(reader.Invoke(stream), Is.EqualTo(value), "The sample values do not match!");
    }
}