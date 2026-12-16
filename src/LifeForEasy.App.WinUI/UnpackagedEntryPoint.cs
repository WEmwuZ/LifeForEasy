// 仅在 -p:UnpackagedTest=true 时参与编译。
// 该模式用于本机无签名证书、未开启开发者模式的情况下直接运行 exe 自测。
#if DISABLE_XAML_GENERATED_MAIN
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.DynamicDependency;

namespace LifeForEasy.App.WinUI;

/// <summary>
/// 非打包（unpackaged）启动入口。
/// 非打包运行必须显式引导 Windows App SDK，否则 WinUI 初始化会失败。
/// </summary>
public static class UnpackagedEntryPoint
{
    [STAThread]
    public static int Main(string[] args)
    {
        // 未处理异常写到临时文件，避免 XAML 崩溃时诊断信息丢失。
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Log(e.Exception);

        try
        {
            const uint majorMinor = 0x00020007;
            if (!Bootstrap.TryInitialize(majorMinor, out var hr))
            {
                Log($"Bootstrap.TryInitialize 失败，HRESULT 0x{hr:X8}");
                return hr;
            }

            WinRT.ComWrappersSupport.InitializeComWrappers();

            Application.Start(_ =>
            {
                var queue = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(queue));

                var app = new App();
                app.UnhandledException += (_, e) =>
                {
                    Log(e.Exception);
                    e.Handled = true;
                };
            });

            return 0;
        }
        catch (Exception ex)
        {
            Log(ex);
            return -1;
        }
    }

    private static void Log(Exception? ex)
    {
        if (ex is null)
        {
            return;
        }

        try
        {
            var path = Path.Combine(Path.GetTempPath(), "LifeForEasy-crash.log");
            File.AppendAllText(path, $"[{DateTime.Now:O}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // 写日志失败时不再抛出新异常。
        }
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "LifeForEasy-crash.log");
            File.AppendAllText(path, $"[{DateTime.Now:O}] {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // 同上。
        }
    }
}
#endif