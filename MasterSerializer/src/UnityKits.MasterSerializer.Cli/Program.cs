using System;
using System.Threading.Tasks;

namespace UnityKits.MasterSerializer.Cli;

static class Program
{
    static Task<int> Main(string[] args) => CliApplication.RunAsync(args, Console.Out, Console.Error);
}
