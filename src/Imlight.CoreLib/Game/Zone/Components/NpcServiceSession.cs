using System.Collections.Generic;

namespace Imlight.CoreLib.Game.Zone.Components;

/// <summary>NPC prompt membership belongs to a wizard's current session, not just its reused object ID.</summary>
internal static class NpcServiceSession {
    /// <summary>Forget stale prompt/render/arrival state for this ID without disturbing other wizards.</summary>
    internal static bool ForgetPrevious<T>(ulong id, T current, IDictionary<ulong, T> interaction,
        IDictionary<ulong, T> render, ISet<ulong> arrival, ISet<T> held) where T : notnull {
        var same = EqualityComparer<T>.Default;
        var replaced = false;
        if (interaction.TryGetValue(id, out var oldInteraction) && !same.Equals(oldInteraction, current)) {
            interaction.Remove(id);
            held.Remove(oldInteraction);
            replaced = true;
        }
        if (render.TryGetValue(id, out var oldRender) && !same.Equals(oldRender, current)) {
            render.Remove(id);
            held.Remove(oldRender);
            replaced = true;
        }
        if (replaced) {
            arrival.Remove(id);
        }
        return replaced;
    }

    /// <summary>Leave only removes the leaving session; late disconnects cannot evict a newer one.</summary>
    internal static bool Leave<T>(ulong id, T leaving, IDictionary<ulong, T> interaction,
        IDictionary<ulong, T> render, ISet<ulong> arrival, ISet<T> held) where T : notnull {
        var same = EqualityComparer<T>.Default;
        var ownInteraction = interaction.TryGetValue(id, out var i);
        var ownRender = render.TryGetValue(id, out var r);
        var newer = (ownInteraction && !same.Equals(i, leaving)) || (ownRender && !same.Equals(r, leaving));
        if (ownInteraction && same.Equals(i, leaving)) {
            interaction.Remove(id);
        }
        if (ownRender && same.Equals(r, leaving)) {
            render.Remove(id);
        }
        held.Remove(leaving);
        if (!newer) {
            arrival.Remove(id);
        }
        return !newer;
    }
}
