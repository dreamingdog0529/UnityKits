using BenchmarkDotNet.Running;

// BenchmarkSwitcher は CLI を解釈してくれます。--filter、--list、--job short などです。
//   dotnet run -c Release --project bench/SignalRouter.Benchmarks -- --filter '*'
//   dotnet run -c Release --project bench/SignalRouter.Benchmarks -- --list flat
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);

public partial class Program { }
