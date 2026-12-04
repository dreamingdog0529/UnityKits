using System;
using System.Threading.Tasks;

namespace MasterSerializer.Cli;

static class Program
{
    static Task<int> Main(string[] args) => CliApplication.RunAsync(args, Console.Out, Console.Error);
}
