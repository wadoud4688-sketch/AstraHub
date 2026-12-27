using System.Runtime.InteropServices;

namespace AstraHub.Core;

public static partial class Audio
{
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long duration, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }

    [ComImport, Guid("4460B3AE-4B44-4527-8676-7548A8ACD260"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEffectsManager
    {
        [PreserveSig] int RegisterAudioEffectsChangedNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterAudioEffectsChangedNotificationCallback(IntPtr client);
        [PreserveSig] int GetAudioEffects(out IntPtr effects, out uint count);
        [PreserveSig] int SetAudioEffectState(Guid effect, int state);
    }

    /// <summary>
    /// Son inaudible (-80 dB) joué sur une sortie choisie, pour que Windows y mette ses effets en marche et qu'on puisse regarder
    /// ce qu'il en fait. À créer, nourrir et fermer sur le même fil, hors du fil d'interface.
    /// </summary>
    public sealed unsafe class Whisper : IDisposable
    {
        private object? _client, _render;
        private readonly uint _size;
        private readonly int _channels, _rate;
        private readonly bool _float;
        private double _turn;

        /// <summary>Résultat de Windows : 0, ou le code de ce qui a été refusé.</summary>
        public int Code { get; }
        public bool Playing => Code == 0;

        public Whisper(string deviceId)
        {
            object? enumerator = null;
            IMMDevice? device = null;
            IntPtr format = IntPtr.Zero;
            try
            {
                enumerator = new MMDeviceEnumerator();
                Guid iid = typeof(IAudioClient).GUID, render = typeof(IAudioRenderClient).GUID;
                if ((Code = ((IMMDeviceEnumerator)enumerator).GetDevice(deviceId, out device)) != 0) return;
                if ((Code = device.Activate(ref iid, 23, IntPtr.Zero, out object client)) != 0) return;
                _client = client;
                var c = (IAudioClient)client;
                if ((Code = c.GetMixFormat(out format)) != 0) return;
                var f = (byte*)format;
                _channels = *(ushort*)(f + 2);
                _rate = *(int*)(f + 4);
                // Le mélangeur de Windows travaille en nombres à virgule ; toute autre forme reste muette, ce qui suffit aussi.
                int kind = *(ushort*)f == 0xFFFE ? *(int*)(f + 24) : *(ushort*)f;
                _float = kind == 3 && *(ushort*)(f + 14) == 32;
                if ((Code = c.Initialize(0 /*partagé*/, 0, 2_000_000 /*200 ms*/, 0, format, IntPtr.Zero)) != 0) return;
                if ((Code = c.GetBufferSize(out _size)) != 0 || (Code = c.GetService(ref render, out object r)) != 0) return;
                _render = r;
                if (!Feed()) { Code = unchecked((int)0x88890004) /*sortie perdue*/; return; }
                Code = c.Start();
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { Code = e.HResult; }
            finally
            {
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        /// <summary>Remplit ce qui a été joué, au moins cinq fois par seconde. Faux : la sortie est perdue.</summary>
        public bool Feed()
        {
            if (_client is not IAudioClient c || _render is not IAudioRenderClient r || c.GetCurrentPadding(out uint waiting) != 0) return false;
            uint room = _size - Math.Min(_size, waiting);
            if (room == 0) return true;
            if (r.GetBuffer(room, out IntPtr data) != 0) return false;
            if (_float)
            {
                var to = (float*)data;
                for (uint i = 0; i < room; i++, _turn += 440.0 / _rate)
                    for (int k = 0; k < _channels; k++) *to++ = (float)(1e-4 * Math.Sin(2 * Math.PI * _turn));
                _turn -= Math.Floor(_turn);
            }
            return r.ReleaseBuffer(room, _float ? 0u : 2u /*silence*/) == 0;
        }

        /// <summary>Effets que Windows dit appliquer à ce son. Null : il ne sait pas le dire (Windows 10).</summary>
        public List<Guid>? Effects()
        {
            if (_client is not IAudioClient c) return null;
            Guid iid = typeof(IAudioEffectsManager).GUID;
            if (c.GetService(ref iid, out object service) != 0) return null;
            try
            {
                if (service is not IAudioEffectsManager m || m.GetAudioEffects(out IntPtr effects, out uint count) != 0) return null;
                var list = new List<Guid>();
                for (uint i = 0; i < count && effects != IntPtr.Zero; i++) list.Add(*(Guid*)(effects + (nint)(i * 24)));   // identifiant, puis deux nombres
                if (effects != IntPtr.Zero) Marshal.FreeCoTaskMem(effects);
                return list;
            }
            finally { Marshal.ReleaseComObject(service); }
        }

        public void Dispose()
        {
            if (_client is IAudioClient c) c.Stop();
            if (_render != null) Marshal.ReleaseComObject(_render);
            if (_client != null) Marshal.ReleaseComObject(_client);
            _render = _client = null;
        }
    }
}
