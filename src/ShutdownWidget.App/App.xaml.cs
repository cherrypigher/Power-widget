using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using ShutdownWidget.App.Services;

namespace ShutdownWidget.App;

public partial class App : Application
{
    private const string MutexName = @"Local\ShutdownWidget.SingleInstance.v1";
    private const int SwShow = 5;
    private const int SwRestore = 9;
    internal static readonly uint ShowRequestMessage = RegisterWindowMessageW("ShutdownWidget.ShowRequest.v1");
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        MiniPerfProbe.MarkStartup("on_startup");
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            ActivateExistingInstance();
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MiniPerfProbe.MarkStartup("before_window_ctor");
        var window = new MainWindow();
        MiniPerfProbe.MarkStartup("after_window_ctor");
        MainWindow = window;
        window.Show();
        MiniPerfProbe.MarkStartup("after_window_show");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The mutex was already released during shutdown.
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        base.OnExit(e);
    }

    private static void ActivateExistingInstance()
    {
        var handle = FindWindowW(null, "定时关机");
        if (handle == IntPtr.Zero)
        {
            return;
        }

        ShowWindow(handle, SwRestore);
        ShowWindow(handle, SwShow);
        if (ShowRequestMessage != 0)
        {
            PostMessageW(handle, ShowRequestMessage, IntPtr.Zero, IntPtr.Zero);
        }

        SetForegroundWindow(handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
