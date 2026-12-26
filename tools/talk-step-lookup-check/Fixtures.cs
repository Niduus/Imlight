using System.Collections.Concurrent;
using System.Xml.Linq;
using Imcodec.ObjectProperty.TypeCache;

namespace Imcodec.ObjectProperty.TypeCache {
    public class QuestTemplate { public string m_questName; public List<object> m_goals = []; }
    public class PersonaGoalTemplate {
        public string m_destinationZone, m_personaName, m_goalName;
        public object m_dialogList;
    }
    public class ActorDialogList { public List<ActorDialog> m_dialogs = []; }
    public class ActorDialog { public List<object> m_dialogEntries = []; }
    public class NPCDialogEntry { public string m_personaName; }
    public class GameObjectTemplate { public string m_displayName; }
}

namespace Imlight.CoreLib.Game.Zone.Core {
    internal static class ZoneObjectTags {
        internal static Dictionary<string, string[]> Data = new(StringComparer.OrdinalIgnoreCase);
        internal static IEnumerable<string> Tags(string zone) => Data.GetValueOrDefault(zone) ?? [];
        internal static void Keep() { }
    }
}

namespace Imlight.CoreLib.Game.Madlibs {
    internal static class QuestMadlibs {
        internal static Dictionary<string, ulong> Ids = new(StringComparer.OrdinalIgnoreCase);
        internal static int Resolutions;
        internal static bool HasObjectFile(string name) => Ids.ContainsKey(name);
        internal static ulong SpeakerTemplateOf(string raw, ulong fallback) {
            Interlocked.Increment(ref Resolutions);
            var name = (raw ?? "").Trim();
            if (name.EndsWith("_Persona", StringComparison.Ordinal)) name = name[..^8];
            if (Ids.TryGetValue(name, out var id)) return id;
            var other = Imlight.CoreLib.Game.Quests.PersonaName.OtherSpelling(name);
            return Ids.GetValueOrDefault(other, fallback);
        }
    }
}

namespace Imlight.CoreLib.Shared.Resources {
    internal static class CoreObjectFactory {
        internal static Dictionary<ulong, string> Data = [];
        internal static ConcurrentDictionary<ulong, GameObjectTemplate> Loaded = [];
        internal static int Parsing;
        internal static GameObjectTemplate GetCoreTemplate(ulong id) {
            if (!Data.TryGetValue(id, out var xml)) return null;
            // Synthetic object definitions, not game data. Real XML parsing on the cold path;
            // model a shared template cache like the production factory.
            return Loaded.GetOrAdd(id, _ => {
                Interlocked.Increment(ref Parsing);
                var doc = XDocument.Parse(xml);
                return new GameObjectTemplate { m_displayName = (string)doc.Root.Element("name") };
            });
        }
    }
}

namespace Imlight.Common {
    internal static class Logger {
        internal static List<string> Events = [];
        internal static (int Changed, int Zones) Summary;
        internal static object[] Args(params object[] args) => args;
        internal static void Information(string message, object[] args) {
            // Keep all ordered semantic logs; compare summary counts, not its measured time values.
            if (message.StartsWith("Talk step copies: {0} talk steps")) Summary = ((int)args[0], (int)args[1]);
            else Events.Add(string.Format(message, args));
        }
    }
}
