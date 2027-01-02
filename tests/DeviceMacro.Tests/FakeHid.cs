using System.Collections.Concurrent;
using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.Tests;

/// <summary>A plug of a made-up device, so that the parts of the app that talk to Windows can be tried too.</summary>
sealed class FakeHid(int input, int output, int feature = 0, int product = 0x1234) : HidDevice
{
    public override int GetMaxInputReportLength() => input;
    public override int GetMaxOutputReportLength() => output;
    public override int GetMaxFeatureReportLength() => feature;
    public override int ProductID => product;
    public override int ReleaseNumberBcd => 0;
    public override int VendorID => 0x1234;
    public override string DevicePath => "fake";
    public override string GetFileSystemName() => "fake";
    public override string GetFriendlyName() => "fake";
    protected override DeviceStream OpenDeviceDirectly(OpenConfiguration openConfig) => throw new NotSupportedException();
}

/// <summary>What is read from a <see cref="FakeHid"/> and written to it. Nothing that comes before somebody reads is lost.</summary>
sealed class FakeHidStream(FakeHid device) : HidStream(device)
{
    readonly BlockingCollection<byte[]> _coming = [];
    public readonly ConcurrentQueue<byte[]> Written = new();
    /// <summary>What the device says to each thing that is written, or null.</summary>
    public Func<byte[], byte[]?>? Answer;

    public void Say(byte[] report) => _coming.Add(report);

    public override int ReadTimeout { get; set; } = 3000;
    public override int WriteTimeout { get; set; } = 3000;
    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count)
    {
        byte[] report;
        try { report = _coming.Take(); }
        catch (InvalidOperationException) { throw new IOException("closed"); }
        report.CopyTo(buffer, offset);
        return report.Length;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        byte[] report = buffer[offset..(offset + count)];
        Written.Enqueue(report);
        if (Answer?.Invoke(report) is { } answer) Say(answer);
    }

    public override void GetFeature(byte[] buffer, int offset, int count) { }
    public override void SetFeature(byte[] buffer, int offset, int count) => Written.Enqueue(buffer[offset..(offset + count)]);
    protected override void Dispose(bool disposing)
    {
        _coming.CompleteAdding();
        base.Dispose(disposing);
    }
}

/// <summary>Gives the app a link that is made already.</summary>
sealed class LinkFinder(IBoxLink link) : IBoxFinder
{
    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return link;
    }
}
