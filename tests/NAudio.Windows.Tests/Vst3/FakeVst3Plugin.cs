using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using NAudio.Vst3.Interop;

namespace NAudio.Windows.Tests.Vst3;

/// <summary>
/// A plug-in and its factory, called through COM like a real one. It is a single-object stereo
/// effect with one parameter, a gain, and it keeps what the host tells it.
/// </summary>
[GeneratedComClass]
internal sealed unsafe partial class FakeVst3Plugin : IPluginFactory, IComponent, IAudioProcessor, IEditController
{
    private double gain = 1;

    public ProcessMode SetupMode { get; private set; }

    public ProcessMode BlockMode { get; private set; }

    /// <summary>The context of each block, or null if it had none.</summary>
    public List<ProcessContext?> Contexts { get; } = [];

    public IComponentHandler Handler { get; private set; }

    public int GetFactoryInfo(out PFactoryInfo info)
    {
        info = default;
        return TResultCodes.NotImplemented;
    }

    public int CountClasses() => 1;

    public int GetClassInfo(int index, out PClassInfo info)
    {
        info = default;
        return TResultCodes.NotImplemented;
    }

    public int CreateInstance(IntPtr cid, IntPtr iid, out IntPtr obj)
    {
        var unknown = Vst3ComWrappers.Instance.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None);
        var result = Marshal.QueryInterface(unknown, in *(Guid*)iid, out obj);
        Marshal.Release(unknown);
        return result;
    }

    public int Initialize(IntPtr context) => TResultCodes.Ok;

    public int Terminate() => TResultCodes.Ok;

    public int GetControllerClassId(IntPtr classId) => TResultCodes.NotImplemented;

    public int SetIoMode(IoMode mode) => TResultCodes.Ok;

    public int GetBusCount(MediaType type, BusDirection dir) => type == MediaType.Audio ? 1 : 0;

    public int GetBusInfo(MediaType type, BusDirection dir, int index, out BusInfo bus)
    {
        bus = default;
        return TResultCodes.NotImplemented;
    }

    public int GetRoutingInfo(ref RoutingInfo inInfo, out RoutingInfo outInfo)
    {
        outInfo = default;
        return TResultCodes.NotImplemented;
    }

    public int ActivateBus(MediaType type, BusDirection dir, int index, byte state) => TResultCodes.Ok;

    public int SetActive(byte state) => TResultCodes.Ok;

    public int SetState(IntPtr state) => TResultCodes.Ok;

    public int GetState(IntPtr state) => TResultCodes.Ok;

    public int SetBusArrangements(IntPtr inputs, int numIns, IntPtr outputs, int numOuts) => TResultCodes.Ok;

    public int GetBusArrangement(BusDirection dir, int index, ref ulong arr)
    {
        arr = SpeakerArrangements.Stereo;
        return TResultCodes.Ok;
    }

    public int CanProcessSampleSize(int symbolicSampleSize) => TResultCodes.Ok;

    public uint GetLatencySamples() => 0;

    public int SetupProcessing(ref ProcessSetup setup)
    {
        SetupMode = (ProcessMode)setup.ProcessMode;
        return TResultCodes.Ok;
    }

    public int SetProcessing(byte state) => TResultCodes.Ok;

    public int Process(ref ProcessData data)
    {
        BlockMode = (ProcessMode)data.ProcessMode;
        Contexts.Add(data.ProcessContext == IntPtr.Zero ? null : *(ProcessContext*)data.ProcessContext);
        if (data.InputParameterChanges != IntPtr.Zero)
        {
            var changes = (IParameterChanges)Vst3ComWrappers.Instance.GetOrCreateObjectForComInstance(data.InputParameterChanges, CreateObjectFlags.UniqueInstance);
            var queue = (IParamValueQueue)Vst3ComWrappers.Instance.GetOrCreateObjectForComInstance(changes.GetParameterData(0), CreateObjectFlags.UniqueInstance);
            queue.GetPoint(queue.GetPointCount() - 1, out _, out gain);
        }
        var inputs = (float**)((AudioBusBuffers*)data.Inputs)->ChannelBuffers;
        var outputs = (float**)((AudioBusBuffers*)data.Outputs)->ChannelBuffers;
        for (var c = 0; c < 2; c++)
        {
            for (var i = 0; i < data.NumSamples; i++)
                outputs[c][i] = inputs[c][i] * (float)gain;
        }
        return TResultCodes.Ok;
    }

    public uint GetTailSamples() => 0;

    public int SetComponentState(IntPtr state) => TResultCodes.Ok;

    public int GetParameterCount() => 0;

    public int GetParameterInfo(int paramIndex, out ParameterInfo info)
    {
        info = default;
        return TResultCodes.NotImplemented;
    }

    public int GetParamStringByValue(uint id, double valueNormalized, IntPtr stringOut) => TResultCodes.NotImplemented;

    public int GetParamValueByString(uint id, IntPtr stringIn, out double valueNormalized)
    {
        valueNormalized = 0;
        return TResultCodes.NotImplemented;
    }

    public double NormalizedParamToPlain(uint id, double valueNormalized) => valueNormalized;

    public double PlainParamToNormalized(uint id, double plainValue) => plainValue;

    public double GetParamNormalized(uint id) => gain;

    public int SetParamNormalized(uint id, double value) => TResultCodes.Ok;

    public int SetComponentHandler(IntPtr handler)
    {
        Handler = (IComponentHandler)Vst3ComWrappers.Instance.GetOrCreateObjectForComInstance(handler, CreateObjectFlags.UniqueInstance);
        return TResultCodes.Ok;
    }

    public IntPtr CreateView(IntPtr name) => IntPtr.Zero;
}
