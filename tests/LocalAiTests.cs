using System;
using System.Collections.Generic;
using System.Text;

namespace Highlate
{
    // Which of the real Ollama and LM Studio are running on this computer, and with which models.
    static class LocalAiTests
    {
        static void Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            foreach (Service s in Service.All)
            {
                if (s.Access != Access.Local) continue;
                try { List<string> all = s.Connect(null, null).Models(delegate { return false; }); Console.WriteLine(s.Name + ": " + string.Join(", ", all) + " -> " + s.Best(all)); }
                catch (Ai.Failure f) { Console.WriteLine(s.Name + ": " + f.Message); }
            }
        }
    }
}
