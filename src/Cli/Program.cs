using System.Linq;
namespace RJWModManager
{
    static class CliMain
    {
        static int Main(string[] args) { return CliMode.Run(new[] { "--cli" }.Concat(args).ToArray()); }
    }
}
