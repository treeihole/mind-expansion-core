using System;

namespace MindExpansion.Core
{
    public static class TypeReferenceProbe
    {
        public static Type[] ReferencedTypes()
        {
            return new[]
            {
                typeof(Verse.Pawn),
                typeof(Verse.PawnRenderNode),
                typeof(HarmonyLib.Harmony),
                typeof(UnityEngine.Vector3),
                typeof(UnityEngine.GUI),
                typeof(MindExpansion.Bridge.RjwBridge)
            };
        }
    }
}
