/*
 * Imlight
 * Copyright (C) 2026 Niduus
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Imcodec.ObjectProperty;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;
using Imlight.CoreLib.Game.Madlibs;
using Imlight.CoreLib.Shared.Resources;

namespace Imlight.CoreLib.Game.Quests;

/// <summary>
/// A line's camera shot films the copy of its speaker standing by the wizard. A quest's shot is fixed to one spot, and
/// an NPC placed twice in a zone (Sandiago, Krokodile Dundara) was filmed at its other spot while the wizard talked to
/// the copy beside them (MoMi, 2026-12-09). The shot is set up again the way the quest filler sets one up
/// (tools/wizard404-quests, World.aim): in front of the speaker, a little above, looking at them.
/// </summary>
internal static class TalkCamera {
    private const float OUT = 290f, UP = 160f, NEAR = 1500f, SAME = 150f;
    private static readonly ConcurrentDictionary<string, Dictionary<string, List<(Imcodec.Math.Vector3 At, float Turn)>>> s_zones =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Reflection.MethodInfo s_clone = typeof(object).GetMethod(
        "MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>The dialog with its shots on the speakers' copies by the wizard; the same dialog when none moves.</summary>
    public static ActorDialog Aim(ActorDialog dialog, string zone, Imcodec.Math.Vector3? wizardAt) {
        if (dialog?.m_dialogEntries is null || string.IsNullOrEmpty(zone) || wizardAt is not { } at
            || !dialog.m_dialogEntries.OfType<NPCDialogEntry>().Any(e => (string)e.m_cameraName == "LOCATION")) {
            return dialog;
        }

        var placed = Copies(zone);
        ActorDialog aimed = null;
        for (var i = 0; i < dialog.m_dialogEntries.Count; i++) {
            if (dialog.m_dialogEntries[i] is not NPCDialogEntry e || (string)e.m_cameraName != "LOCATION"
                || Name(QuestMadlibs.SpeakerTemplateOf(e.m_personaName, e.m_actorTemplateID)) is not { Length: > 0 } name
                || !placed.TryGetValue(name, out var copies)) {
                continue;
            }

            var near = copies.MinBy(c => Flat(c.At, at.X, at.Y));
            if (Flat(near.At, at.X, at.Y) > NEAR * NEAR) {
                continue;
            }

            // What the shot looks at now: OUT along its yaw (from +Y towards +X) from the camera.
            var lookX = e.m_cameraOffsetX + MathF.Sin(e.m_yaw) * OUT;
            var lookY = e.m_cameraOffsetY + MathF.Cos(e.m_yaw) * OUT;
            if (Flat(near.At, lookX, lookY) <= SAME * SAME) {
                continue;
            }

            var copy = (NPCDialogEntry)s_clone.Invoke(e, null);
            var outward = -MathF.PI / 2 - near.Turn;
            copy.m_cameraOffsetX = near.At.X + MathF.Cos(outward) * OUT;
            copy.m_cameraOffsetY = near.At.Y + MathF.Sin(outward) * OUT;
            copy.m_cameraOffsetZ = near.At.Z + UP;
            copy.m_yaw = MathF.Atan2(near.At.X - copy.m_cameraOffsetX, near.At.Y - copy.m_cameraOffsetY);
            if (aimed is null) {
                aimed = (ActorDialog)s_clone.Invoke(dialog, null);
                aimed.m_dialogEntries = [.. dialog.m_dialogEntries];
            }
            aimed.m_dialogEntries[i] = copy;
            Logger.Debug("Talk camera: line {0} of {1} films its speaker's copy by the wizard in {2}.",
                Logger.Args(i + 1, (string)dialog.m_dialogTag, zone));
        }

        return aimed ?? dialog;
    }

    private static float Flat(Imcodec.Math.Vector3 a, float x, float y) => (a.X - x) * (a.X - x) + (a.Y - y) * (a.Y - y);

    // The NPC's name: its copies are often other objects of that name (Krokodile Dundara is WL-OUT-NPC02 in the lines and
    // WL-OUT-NPC02-B where the wizard talks to him, MoMi 2026-12-09), as TalkStepCopies matches them.
    private static string Name(ulong templateId)
        => templateId != 0 && CoreObjectFactory.GetCoreTemplate(templateId) is GameObjectTemplate t ? (string)t.m_displayName ?? "" : "";

    // NPC name -> its placed copies in the zone (spot, ground turn), from the zone file, read once. Only the stand-ins the
    // server leaves out are left out here: Hope Springs' Krokodile Dundara by Judge Hopner is
    // WL-StandIn-KrokodileDundara_NearHopner, shown in game, and with every stand-in left out his lines were filmed across
    // town at his other spot (MoMi, 2026-12-09).
    private static Dictionary<string, List<(Imcodec.Math.Vector3 At, float Turn)>> Copies(string zone)
        => s_zones.GetOrAdd(zone, z => {
            var map = new Dictionary<string, List<(Imcodec.Math.Vector3, float)>>(StringComparer.OrdinalIgnoreCase);
            if (!ResourceManager.TryLoadArchive(z, out var wad)) return map;
            var data = ResourceManager.OpenZoneData(wad)?.ToArray();
            if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zoneData)) return map;
            foreach (var o in zoneData?.m_objectList ?? []) {
                if (o is null || CoreObjectFactory.GetCoreTemplate(o.m_templateID.Full) is not GameObjectTemplate t
                    || Imlight.CoreLib.Game.Zone.Supervisors.ZoneObjectSupervisor.IsUnusedEditorStandIn(t)
                    || Name(o.m_templateID.Full) is not { Length: > 0 } name) continue;
                if (!map.TryGetValue(name, out var list)) map[name] = list = [];
                list.Add((o.m_location, o.m_orientation.Z));
            }
            return map;
        });
}
