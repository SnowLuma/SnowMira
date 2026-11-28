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

    public static void Forward(Guid profileId)
    {
        using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        client.Connect(5000);
        if (GetNamedPipeServerProcessId(client.SafePipeHandle, out uint pid)) AllowSetForegroundWindow(pid);
        client.Write(profileId.ToByteArray());
    }

    public static async Task ListenAsync(ManagerWindow manager, CancellationToken stop)
    {
        using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var id = new byte[16];
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    timeout.CancelAfter(TimeSpan.FromSeconds(3));
                    await server.ReadExactlyAsync(id, timeout.Token).ConfigureAwait(false);
                    manager.RequestActivation(new Guid(id));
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
