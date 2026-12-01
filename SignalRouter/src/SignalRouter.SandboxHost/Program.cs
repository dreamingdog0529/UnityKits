using System;
using System.Globalization;
using System.IO;
using System.Threading;
using SignalRouter.Adapter.Unity;
using SignalRouter.Adapter.Unity.Tests;
using SignalRouter.Codec.Recording;

// サンドボックスのカタログワールドとそのゲートウェイを、エンジンの外でホストします。
// エディタでは MonoBehaviour が回すフレームループを、ここではタイマーで回しています。
// おかげで、コマンドラインのお供をどこでも通しで試すことができます。

var connectionFile = "./signalrouter.json";
var storeDir = "./signalrouter-store";
var frameMilliseconds = 10;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--connection-file" when i + 1 < args.Length:
            connectionFile = args[++i];
            break;
        case "--store" when i + 1 < args.Length:
            storeDir = args[++i];
            break;
        case "--frame-ms" when i + 1 < args.Length:
            frameMilliseconds = int.Parse(args[++i], CultureInfo.InvariantCulture);
            break;
        default:
            Console.Error.WriteLine("Unknown argument: " + args[i]);
            return 2;
    }
}

Directory.CreateDirectory(storeDir);
var store = new FileArtifactStore(storeDir);
var world = CatalogSampleWorldInstance.Create(store: store);
using var gateway = new GatewayHost(world, new GatewayOptions { Port = 0, ConnectionFilePath = Path.GetFullPath(connectionFile) });
gateway.Start();
Console.WriteLine("sandbox gateway listening at " + gateway.Url);
Console.WriteLine("connection file: " + Path.GetFullPath(connectionFile));

using var stopped = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    stopped.Set();
};
AppDomain.CurrentDomain.ProcessExit += (_, _) => stopped.Set();

while (!stopped.IsSet)
{
    world.Host.PumpHost.DriveFrame();
    gateway.ProcessPending();
    Thread.Sleep(frameMilliseconds);
}

gateway.Dispose();
world.Host.TearDown();
return 0;
