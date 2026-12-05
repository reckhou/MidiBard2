using System;
// using System.Runtime.InteropServices;

// using Dalamud.Hooking;


namespace MidiBard.Managers;

#if DEBUG
unsafe class Testhooks : IDisposable
{
    /*
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    public delegate IntPtr SetOptionDelegate(IntPtr configModule, uint id, int value, int unknown, byte unk2, byte unk3);
    public Hook<SetOptionDelegate> SetoptionHook;

    public delegate long HandleOthers_141198820(long a1, float a2);
    public Hook<HandleOthers_141198820> HandleOthers_141198820Hook;

    //sub_141198360 上一层
    public delegate void ScanningSelfNotePressDelegate(long a1, sbyte* a2, long a3);
    public Hook<ScanningSelfNotePressDelegate> EncodingSelfNotesHook;

    //the function accessing tone value when play notes
    public delegate long PlayNoteWithToneDelegate(long a1, long a2, long a3, uint a4, uint a5, byte a6);
    public Hook<PlayNoteWithToneDelegate> PlayNoteWithToneHook;

    public delegate long sub_14050EC70(long a1, long a2, long a3, int a4);
    public Hook<sub_14050EC70> sub_14050EC70Hook;

    public delegate void sub_140C7ED20(IntPtr agentPerformance, int note, byte isPressing);
    public Hook<sub_140C7ED20> playnoteHook;

    public delegate long sub_1401EF560(long a1);
    public Hook<sub_1401EF560> GetETHook;

    public delegate byte sub_140C7D860(long a1, long a2);

    public Hook<sub_140C7D860> ChangeKeyboardLayoutHook;
    private readonly AsmHook GuitarToneFixHook;

    public const int min = 39;
    public const int max = 75;
    public const int off = -100;

    public void noteOn(int note)
    {
        if (note is < min or > max)
        {
            throw new ArgumentOutOfRangeException("note", "note must in range of 39-75 (c3-c6)");
        }

        playnoteHook.Original((nint)AgentPerformanceMode.Instance(), note, 1);
    }

    public void noteOff()
    {
        playnoteHook.Original((nint)AgentPerformanceMode.Instance(), off, 0);
    }

    long sub_1404AF1A0(long a1)
    {
        long result; // rax

        if ((*(byte*)a1 & 0xF) != 0)
            result = *(uint*)(a1 + 8);
        else
            result = 0;
        return result;
    }
    */

    private Testhooks()
    {
        //GetETHook = new Hook<sub_1401EF560>(Offsets.Instance.GetErozeaTime, a1 =>
        //{
        //    var original = GetETHook.Original(a1);
        //    DalamudApi.PluginLog.Information(original.ToString());
        //    return original;
        //});
        //GetETHook.Enable();




        //8 1 2 1 1 enable
        //8 0 2 1 1 disable
        //SetoptionHook = new Hook<SetOptionDelegate>(Offsets.SetOption,
        //    (module, id, value, unknown, unk2, unk3) =>
        //    {
        //        DalamudApi.PluginLog.Information($"{module.ToInt64():X}, kind: {id} value: {value}, unk: {unknown}, unk2: {unk2}, unk3: {unk3}");
        //        PluginUI.configIndex = (int)id;
        //        PluginUI.configValue = (int)value;
        //        return SetoptionHook.Original(module, id, value, unknown, unk2, unk3);
        //    });
        //SetoptionHook.Enable();

        //ChangeKeyboardLayoutHook = new Hook<sub_140C7D860>(Offsets.ChangeKeyboardLayout, (a1, a2) =>
        //{
        //    var a2p = sub_1404AF1A0(a2);
        //    var ret = ChangeKeyboardLayoutHook.Original(a1, a2);
        //    DalamudApi.PluginLog.Information($"{a1:X} {a2:X} {a2p:X} {ret}");
        //    return ret;
        //});
        //ChangeKeyboardLayoutHook.Enable();

        //sub_14050EC70Hook = new Hook<sub_14050EC70>(
        //    api.SigScanner.ScanText("48 89 5C 24 ?? 57 48 83 EC 40 C7 02 ?? ?? ?? ?? 41 8B F9 "),
        //    (a1, a2, a3, a4) =>
        //    {
        //        var original = sub_14050EC70Hook.Original(a1, a2, a3, a4);
        //        DalamudApi.PluginLog.Warning($"{original:X} {a1:X} {a2:X} {a3:X} {a4:X}");
        //        return original;
        //    });
        //sub_14050EC70Hook.Enable();

        //EncodingSelfNotesHook = new Hook<ScanningSelfNotePressDelegate>(api.SigScanner.ScanText("E9 ?? ?? ?? ?? 0F 2F 0D ?? ?? ?? ?? "),
        //    (a1, a2, a3) =>
        //    {
        //        EncodingSelfNotesHook.Original(a1, a2, a3);
        //        DalamudApi.PluginLog.Warning($"{a1:X} {(long)a2:X} {a3:X}");
        //    });
        //EncodingSelfNotesHook.Enable();

        //HandleOthers_141198820Hook = new Hook<HandleOthers_141198820>(
        //    api.SigScanner.ScanText("48 8B C4 48 89 58 10 48 89 68 20 56 "),
        //    (a1, a2) =>
        //    {
        //        var ret = HandleOthers_141198820Hook.Original(a1, a2);
        //        DalamudApi.PluginLog.Warning($"{ret:X} {a1:X} {a2}");
        //        return ret;
        //    });
        //HandleOthers_141198820Hook.Enable();



        //      playnoteHook = new Hook<sub_140C7ED20>(Offsets.PressNote, (agentPerformance, note, isPressing) =>
        //    {
        //        //DalamudApi.PluginLog.Verbose($"{agentPerformance.ToInt64():X}, {note}, {isPressing}");
        //        if (!MidiBard.IsPlaying || note != off)
        //        {
        //            playnoteHook.Original.Invoke(agentPerformance, note, isPressing);
        //        }
        //    });

        //    //playnoteHook.Enable();
    }

    // public static Testhooks Instance { get; } = new Testhooks();

    public void Dispose()
    {
        /*
        GuitarToneFixHook?.Dispose();
        HandleOthers_141198820Hook?.Dispose();
        EncodingSelfNotesHook?.Dispose();
        PlayNoteWithToneHook?.Dispose();
        sub_14050EC70Hook?.Dispose();
        GetETHook?.Dispose();
        SetoptionHook?.Dispose();
        ChangeKeyboardLayoutHook?.Dispose();
        playnoteHook?.Dispose();
        */
    }

}
#endif

