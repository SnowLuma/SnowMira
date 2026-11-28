using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SnowMira;

internal static class ManagerActivation
{
    private static string PipeName
    {
        get
        {
            using var process = Process.GetCurrentProcess();
            return $"{Program.AppName}.Activate.{process.SessionId}";
        }
    }

    public static void Forward()
    {
        using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        client.Connect(5000);
        if (GetNamedPipeServerProcessId(client.SafePipeHandle, out uint pid)) AllowSetForegroundWindow(pid);
        client.WriteByte(1);
    }

    public static async Task ListenAsync(ManagerWindow manager, CancellationToken stop)
    {
        using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var signal = new byte[1];
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    timeout.CancelAfter(TimeSpan.FromSeconds(3));
                    await server.ReadExactlyAsync(signal, timeout.Token).ConfigureAwait(false);
                    manager.RequestActivation();
                }
                catch (IOException) { } // A second instance can exit before handing off the complete request.
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
                finally { server.Disconnect(); }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint pid);
}
