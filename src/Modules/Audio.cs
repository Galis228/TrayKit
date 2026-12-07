// Звук: выключение микрофона горячей клавишей (с иконкой и подсказкой) и быстрый выбор устройства вывода.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrayKit
{
    class AudioModule : Module
    {
        public override string Id { get { return "Audio"; } }
        public override string Title { get { return "Звук и микрофон"; } }
        public override string Description { get { return "Выключение микрофона горячей клавишей с красной иконкой в трее и переключение колонок/наушников в один клик."; } }

        readonly TrayIcon icon;
        int hotkeyId;

        public AudioModule() { icon = NewIcon("Микрофон"); }

        protected override void Start()
        {
            string hk = S("MicHotkey", "Ctrl+Alt+M");
            if (hk != "") hotkeyId = App.Msg.AddHotkey(hk, ToggleMic);
            icon.Click = ToggleMic;
        }

        protected override void Stop() { App.Msg.RemoveHotkey(hotkeyId); hotkeyId = 0; }

        void ToggleMic()
        {
            bool? muted = Audio.MicMuted();
            if (muted == null) { Osd.Show("Микрофон не найден"); return; }
            Audio.SetMicMuted(!muted.Value);
            Osd.Show(muted.Value ? "Микрофон включён" : "Микрофон выключен");
            UpdateIcon();
        }

        public override void Tick(int sec)
        {
            if (sec % 2 == 0) UpdateIcon();
        }

        void UpdateIcon()
        {
            string mode = S("MicIcon", "muted");
            if (mode == "never") { icon.Visible = false; return; }
            bool? muted = Audio.MicMuted();
            if (muted == null || (mode == "muted" && !muted.Value)) { icon.Visible = false; return; }
            icon.Set("M", muted.Value ? C("MutedColor", Color.FromArgb(0xFF, 0x52, 0x52)) : C("OnColor", Color.FromArgb(0x81, 0xC7, 0x84)),
                "Микрофон " + (muted.Value ? "выключен" : "включён") + " (клик — переключить)");
        }

        public override void Menu(ToolStripItemCollection items)
        {
            bool? muted = Audio.MicMuted();
            if (muted != null) items.Add(Ui.Item("Микрофон выключен", ToggleMic, muted.Value));

            var outs = Audio.Outputs();
            if (outs.Count > 0)
            {
                var m = Ui.Sub("Вывод звука");
                foreach (var d in outs)
                {
                    string id = d.Id;
                    m.DropDownItems.Add(Ui.Item(d.Name, () => Audio.SetDefault(id), d.IsDefault));
                }
                m.DropDownItems.Add(new ToolStripSeparator());
                m.DropDownItems.Add(Ui.Item("Микшер громкости", () => System.Diagnostics.Process.Start("ms-settings:apps-volume")));
                items.Add(m);
            }
        }

        List<Audio.Device> outsCached = new List<Audio.Device>();

        public override void Flyout(FPage p)
        {
            bool? muted = Audio.MicMuted();
            if (muted != null)
                p.Tile("\uE720", "Микрофон", muted.Value ? "Выключен" : "Включён", !muted.Value, () => ToggleMic());
            if (p.Fresh) outsCached = Audio.Outputs();
            if (outsCached.Count > 0)
            {
                var def = outsCached.Find(d => d.IsDefault);
                p.Tile("\uE767", "Звук", def != null ? def.Name : "", false, null, pg =>
                {
                    foreach (var d in Audio.Outputs()) { string id = d.Id; pg.Item(d.Name, () => { Audio.SetDefault(id); outsCached = Audio.Outputs(); }, d.IsDefault, "\uE7F5"); }
                    pg.Item("Микшер громкости", () => System.Diagnostics.Process.Start("ms-settings:apps-volume"), false, "\uE713").CloseAfter = true;
                });
            }
        }

        public override void Settings(Page p)
        {
            p.Hotkey(K("MicHotkey"), "Горячая клавиша микрофона", "Ctrl+Alt+M");
            p.Choice(K("MicIcon"), "Иконка микрофона", new[] { "muted", "always", "never" }, new[] { "Только когда выключен", "Всегда", "Не показывать" }, "muted");
            p.Color(K("MutedColor"), "Цвет: выключен", Color.FromArgb(0xFF, 0x52, 0x52));
            p.Color(K("OnColor"), "Цвет: включён", Color.FromArgb(0x81, 0xC7, 0x84));
            p.Note("Выключаются все микрофоны по умолчанию (для приложений и для связи).");
        }
    }

    // ------------------------------------------------ Core Audio (COM)
    static class Audio
    {
        public class Device { public string Id, Name; public bool IsDefault; }

        const int eRender = 0, eCapture = 1, DEVICE_STATE_ACTIVE = 1;
        const int eConsole = 0, eMultimedia = 1, eCommunications = 2;
        static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

        static IMMDeviceEnumerator Enumerator() { return (IMMDeviceEnumerator)new MMDeviceEnumeratorCom(); }

        static IAudioEndpointVolume Volume(IMMDevice dev)
        {
            object o;
            Guid iid = IID_IAudioEndpointVolume;
            if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o) != 0) return null;
            return (IAudioEndpointVolume)o;
        }

        static IMMDevice DefaultMic(IMMDeviceEnumerator en, int role)
        {
            IMMDevice d;
            return en.GetDefaultAudioEndpoint(eCapture, role, out d) == 0 ? d : null;
        }

        public static bool? MicMuted()
        {
            IMMDeviceEnumerator en = null; IMMDevice d = null; IAudioEndpointVolume v = null;
            try
            {
                en = Enumerator();
                d = DefaultMic(en, eCommunications) ?? DefaultMic(en, eConsole);
                if (d == null) return null;
                v = Volume(d);
                bool m;
                if (v == null || v.GetMute(out m) != 0) return null;
                return m;
            }
            catch (Exception ex) { Log.Write("MicMuted", ex); return null; }
            finally { Release(v); Release(d); Release(en); }
        }

        public static void SetMicMuted(bool mute)
        {
            IMMDeviceEnumerator en = null;
            try
            {
                en = Enumerator();
                foreach (int role in new[] { eConsole, eCommunications })
                {
                    IMMDevice d = DefaultMic(en, role);
                    if (d == null) continue;
                    var v = Volume(d);
                    Guid ctx = Guid.Empty;
                    if (v != null) v.SetMute(mute, ref ctx);
                    Release(v); Release(d);
                }
            }
            finally { Release(en); }
        }

        public static List<Device> Outputs()
        {
            var r = new List<Device>();
            IMMDeviceEnumerator en = null; IMMDeviceCollection col = null;
            try
            {
                en = Enumerator();
                string defId = null;
                IMMDevice def;
                if (en.GetDefaultAudioEndpoint(eRender, eMultimedia, out def) == 0) { def.GetId(out defId); Release(def); }
                if (en.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out col) != 0) return r;
                int n; col.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice d;
                    if (col.Item(i, out d) != 0) continue;
                    string id; d.GetId(out id);
                    r.Add(new Device { Id = id, Name = FriendlyName(d) ?? id, IsDefault = id == defId });
                    Release(d);
                }
            }
            catch (Exception ex) { Log.Write("Audio outputs", ex); }
            finally { Release(col); Release(en); }
            return r;
        }

        static string FriendlyName(IMMDevice d)
        {
            IPropertyStore ps = null;
            try
            {
                if (d.OpenPropertyStore(0 /*STGM_READ*/, out ps) != 0) return null;
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                PROPVARIANT pv;
                if (ps.GetValue(ref key, out pv) != 0) return null;
                string s = pv.vt == 31 /*VT_LPWSTR*/ ? Marshal.PtrToStringUni(pv.p) : null;
                PropVariantClear(ref pv);
                return s;
            }
            finally { Release(ps); }
        }

        public static void SetDefault(string id)
        {
            object o = new PolicyConfigCom();
            try
            {
                var pc = (IPolicyConfig)o;
                pc.SetDefaultEndpoint(id, eConsole);
                pc.SetDefaultEndpoint(id, eMultimedia);
                pc.SetDefaultEndpoint(id, eCommunications);
            }
            finally { Release(o); }
        }

        static void Release(object o) { if (o != null) try { Marshal.ReleaseComObject(o); } catch { } }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

        [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p; public IntPtr p2; }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }
        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore props);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int i, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out int count);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        // Недокументированный, но стабильный с Windows 7 интерфейс (им пользуются EarTrumpet, SoundSwitch).
        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
            [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
            [PreserveSig] int ResetDeviceFormat(IntPtr a);
            [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
            [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
            [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
            [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
            [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
            [PreserveSig] int GetPropertyValue(IntPtr a, int b, IntPtr c, IntPtr d);
            [PreserveSig] int SetPropertyValue(IntPtr a, int b, IntPtr c, IntPtr d);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
        }
    }
}
