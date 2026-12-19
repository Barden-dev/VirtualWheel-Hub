using System;
using System.Runtime.InteropServices;
using System.Threading;
using SimRacingHub.Core;
using SimRacingHub.Application.Contracts;
using System.Collections.Generic;

namespace SimRacingHub.Input
{
    public class RawInputWorker : IDisposable
    {
        private const int StartupTimeoutMs = 2000;
        private const int StopHandshakeTimeoutMs = 2000;
        private const int ThreadJoinTimeoutMs = 1000;

        private readonly object _lifecycleLock = new object();

        private readonly ManualResetEventSlim _startupComplete = new ManualResetEventSlim(false);
        private Thread? _workerThread;
        private volatile bool _isRunning;
        private volatile bool _startupSucceeded;
        private volatile IntPtr _hwnd;
        private bool _disposed;

        internal event Action<WindowsRawPacket>? Packet;
        private static readonly int[] MouseKeys = { 1, 2, 4, 5, 6 };
        private readonly Dictionary<IntPtr, string> _paths = new();
        private readonly Dictionary<IntPtr, (int X, int Y)> _absolute = new();
        private string DevicePath(IntPtr handle)
        {
            if (!_paths.TryGetValue(handle, out var path)) _paths[handle] = path = WindowsRawDevices.Path(handle);
            return path;
        }

        internal void UpdateDevices(WindowsRawDevice[] devices, IntPtr? removed = null)
        {
            string? removedPath = null;
            if (removed.HasValue) _paths.TryGetValue(removed.Value, out removedPath);
            bool hadTouchpad = _paths.ContainsValue(WindowsRawDevices.PrecisionTouchpadPath);
            _paths.Clear();
            foreach (var device in devices) _paths[device.Handle] = device.Option.Path;
            if (removed.HasValue) _absolute.Remove(removed.Value);
            bool lostTouchpad = hadTouchpad && !_paths.ContainsValue(WindowsRawDevices.PrecisionTouchpadPath);
            if (lostTouchpad)
            {
                _absolute.Remove(IntPtr.Zero);
                Packet?.Invoke(new(WindowsRawDevices.PrecisionTouchpadPath, InputDeviceKind.Mouse, Removed: true));
            }
            if (!string.IsNullOrEmpty(removedPath) && removedPath != WindowsRawDevices.PrecisionTouchpadPath)
                Packet?.Invoke(new(removedPath, InputDeviceKind.Mouse, Removed: true));
        }

        // Raw Input is a producer for the real-time steering loop.  Do not run
        // steering math (or take a lock) on this message-pump thread: a burst of
        // WM_INPUT messages must be reduced to one cheap atomic operation.
        private long _pendingDeltaX;

        public bool IsRunning => _isRunning;
        public int ConsumeDeltaX()
        {
            long value = Interlocked.Exchange(ref _pendingDeltaX, 0);
            return value > int.MaxValue ? int.MaxValue : value < int.MinValue ? int.MinValue : (int)value;
        }

        public bool Start()
        {
            lock (_lifecycleLock)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(RawInputWorker));
                if (_isRunning) return _startupSucceeded;

                _startupComplete.Reset();
                _startupSucceeded = false;
                _isRunning = true;

                _workerThread = new Thread(WorkerLoop)
                {
                    Name = "RawInput_HighPriority_Thread",
                    IsBackground = true,
                    // Stay responsive when foreground games saturate CPU in large races
                    // without using Highest/TimeCritical priority.
                    Priority = ThreadPriority.AboveNormal
                };

                _workerThread.SetApartmentState(ApartmentState.STA);
                _workerThread.Start();
            }

            try
            {
                if (!_startupComplete.Wait(StartupTimeoutMs))
                {
                    AppLogger.Instance.LogError($"Raw input worker did not initialise within {StartupTimeoutMs} ms");
                    return false;
                }
            }
            catch (ObjectDisposedException)
            {
                return false;
            }

            return _startupSucceeded;
        }

        public void Stop()
        {
            Thread? thread;

            lock (_lifecycleLock)
            {
                thread = _workerThread;
                _isRunning = false;
                if (thread == null) return;
            }

            try { _startupComplete.Wait(StopHandshakeTimeoutMs); }
            catch (ObjectDisposedException) { }

            IntPtr hwnd = _hwnd;
            if (hwnd != IntPtr.Zero && !PostMessage(hwnd, WM_QUIT, IntPtr.Zero, IntPtr.Zero))
            {
                AppLogger.Instance.LogWarning($"Could not post WM_QUIT to the raw input window (Win32 error {Marshal.GetLastWin32Error()})");
            }

            if (!thread.Join(ThreadJoinTimeoutMs))
            {
                AppLogger.Instance.LogWarning($"Raw input worker thread did not exit within {ThreadJoinTimeoutMs} ms");
            }

            lock (_lifecycleLock)
            {
                if (ReferenceEquals(_workerThread, thread)) _workerThread = null;
            }
        }

        private void WorkerLoop()
        {
            try
            {
                IntPtr hwnd = CreateWindowEx(0, "Message", null, 0, 0, 0, 0, 0, (IntPtr)HWND_MESSAGE, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (hwnd == IntPtr.Zero)
                {
                    AppLogger.Instance.LogError($"Could not create the raw input message window (Win32 error {Marshal.GetLastWin32Error()}). Mouse steering is unavailable.");
                    return;
                }

                _hwnd = hwnd;

                RAWINPUTDEVICE[] rid = new RAWINPUTDEVICE[2];
                rid[0].usUsagePage = 0x01; // Generic Desktop Controls
                rid[0].usUsage = 0x02;     // Mouse
                rid[0].dwFlags = RIDEV_INPUTSINK | 0x2000; // device notifications
                rid[0].hwndTarget = hwnd;
                rid[1] = rid[0];
                rid[1].usUsage = 0x06; // Keyboard

                if (!RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE))))
                {
                    AppLogger.Instance.LogError($"Could not register the mouse for raw input (Win32 error {Marshal.GetLastWin32Error()}). Mouse steering is unavailable.");
                    return;
                }

                _absolute.Clear();
                _paths.Clear();
                UpdateDevices(WindowsRawDevices.Discover());
                Interlocked.Exchange(ref _pendingDeltaX, 0);
                _startupSucceeded = true;
                _startupComplete.Set();

                PumpMessages();
            }
            catch (Exception ex)
            {
                _startupSucceeded = false;
                AppLogger.Instance.LogError("Raw input worker thread failed", ex);
            }
            finally
            {
                _isRunning = false;
                Packet?.Invoke(new("", InputDeviceKind.Mouse, Reset: true));

                IntPtr hwnd = _hwnd;
                _hwnd = IntPtr.Zero;
                if (hwnd != IntPtr.Zero && !DestroyWindow(hwnd))
                {
                    AppLogger.Instance.LogWarning($"Could not destroy the raw input window (Win32 error {Marshal.GetLastWin32Error()})");
                }

                try { _startupComplete.Set(); } catch (ObjectDisposedException) { }
            }
        }

        private void PumpMessages()
        {
            while (_isRunning)
            {
                int result = GetMessage(out MSG msg, IntPtr.Zero, 0, 0);

                if (result == 0) break;
                if (result == -1)
                {
                    AppLogger.Instance.LogError($"GetMessage failed in the raw input loop (Win32 error {Marshal.GetLastWin32Error()})");
                    break;
                }

                if (msg.message == 0x00FE) // WM_INPUT_DEVICE_CHANGE
                {
                    UpdateDevices(WindowsRawDevices.Discover(), msg.wParam == (IntPtr)2 ? msg.lParam : null);
                }
                if (msg.message == WM_INPUT)
                {
                    ProcessRawInput(msg.lParam);
                }

                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }

        private void ProcessRawInput(IntPtr lParam)
        {
            uint dwSize = 0;
            GetRawInputData(lParam, RID_INPUT, IntPtr.Zero, ref dwSize, (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER)));

            if (dwSize < Marshal.SizeOf<RAWINPUTHEADER>() || dwSize > 65536) return;

            unsafe
            {
                byte* buffer = stackalloc byte[(int)dwSize];
                if (GetRawInputData(lParam, RID_INPUT, (IntPtr)buffer, ref dwSize, (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER))) == dwSize)
                {
                    ProcessPacket(new ReadOnlySpan<byte>(buffer, (int)dwSize), DevicePath(((RAWINPUTHEADER*)buffer)->hDevice));
                }
            }
        }

        internal unsafe void ProcessPacket(ReadOnlySpan<byte> packet, string path)
        {
            if (packet.Length < Marshal.SizeOf<RAWINPUTHEADER>()) return;
            fixed (byte* buffer = packet)
            {
                var header = *(RAWINPUTHEADER*)buffer;
                byte* data = buffer + Marshal.SizeOf<RAWINPUTHEADER>();
                if (header.dwType == RIM_TYPEMOUSE && packet.Length >= Marshal.SizeOf<RAWINPUTHEADER>() + sizeof(RAWMOUSE))
                {
                    if (header.hDevice == IntPtr.Zero && path.Length == 0)
                        path = WindowsRawDevices.PrecisionTouchpadPath;
                    var mouse = *(RAWMOUSE*)data;
                    int x = mouse.lLastX, y = mouse.lLastY;
                    if ((mouse.usFlags & MOUSE_MOVE_ABSOLUTE) != 0)
                    {
                        bool known = _absolute.TryGetValue(header.hDevice, out var previous);
                        _absolute[header.hDevice] = (x, y);
                        x = known ? x - previous.X : 0;
                        y = known ? y - previous.Y : 0;
                    }
                    else _absolute.Remove(header.hDevice);
                    if (x != 0) Interlocked.Add(ref _pendingDeltaX, x);
                    Packet?.Invoke(new(path, InputDeviceKind.Mouse, x, y));
                    for (int i = 0; i < MouseKeys.Length; i++)
                    {
                        if ((mouse.ulButtons & (1u << (i * 2))) != 0)
                            Packet?.Invoke(new(path, InputDeviceKind.Mouse, Key: MouseKeys[i], Down: true));
                        if ((mouse.ulButtons & (2u << (i * 2))) != 0)
                            Packet?.Invoke(new(path, InputDeviceKind.Mouse, Key: MouseKeys[i], Down: false));
                    }
                }
                else if (header.dwType == 1 && packet.Length >= Marshal.SizeOf<RAWINPUTHEADER>() + sizeof(RAWKEYBOARD))
                {
                    var keyboard = *(RAWKEYBOARD*)data;
                    int key = keyboard.VKey;
                    if (key == 255) return; // keyboard overrun
                    if (key == 16) key = keyboard.MakeCode == 0x36 ? 161 : 160;
                    if (key == 17) key = (keyboard.Flags & 2) != 0 ? 163 : 162;
                    if (key == 18) key = (keyboard.Flags & 2) != 0 ? 165 : 164;
                    Packet?.Invoke(new(path, InputDeviceKind.Keyboard, Key: key, Down: (keyboard.Flags & 1) == 0));
                }
            }
        }

        public void Dispose()
        {
            lock (_lifecycleLock)
            {
                if (_disposed) return;
                _disposed = true;
            }

            Stop();
            _startupComplete.Dispose();
        }

        // ================= WIN32 API =================
        private const int HWND_MESSAGE = -3;
        private const uint WM_INPUT = 0x00FF;
        private const uint WM_QUIT = 0x0012;
        private const uint RIDEV_INPUTSINK = 0x00000100;
        private const uint RID_INPUT = 0x10000003;
        private const uint RIM_TYPEMOUSE = 0;
        private const ushort MOUSE_MOVE_ABSOLUTE = 0x0001;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWMOUSE
        {
            public ushort usFlags;
            public uint ulButtons;
            public uint ulRawButtons;
            public int lLastX;
            public int lLastY;
            public uint ulExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWKEYBOARD
        {
            public ushort MakeCode, Flags, Reserved, VKey;
            public uint Message, ExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x; public int y; }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr CreateWindowEx(
           uint dwExStyle, string lpClassName, string? lpWindowName, uint dwStyle,
           int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
           IntPtr hInstance, IntPtr lpParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr hwnd);
    }
}
