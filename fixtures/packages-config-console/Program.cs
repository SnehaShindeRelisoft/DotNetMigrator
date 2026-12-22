using System;

namespace PackagesConfigConsole
{
    internal static class Program
    {
        private static void Main()
        {
            var payload = Newtonsoft.Json.JsonConvert.SerializeObject(new { ok = true });
            Console.WriteLine(payload);
        }
    }
}
