using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace MindExpansion.Providers
{
    public interface IPortraitOverlayProvider
    {
        int Priority { get; }
        void DrawPortraitOverlay(Pawn pawn, Rect rect);
    }

    public interface IInspectorSkinProvider
    {
        int Priority { get; }
        void DrawInspectorSkin(ISelectable selected, Rect rect);
    }

    public interface IGizmoOverrideProvider
    {
        int Priority { get; }
        void OverrideGizmos(Pawn pawn, List<Gizmo> gizmos);
    }

    public interface IThoughtTextRewriteHook
    {
        int Priority { get; }
        bool TryRewriteThoughtText(Pawn pawn, Thought thought, ref string text);
    }

    public static class MindExpansionProviders
    {
        private static readonly object Sync = new object();
        private static readonly List<IPortraitOverlayProvider> PortraitProviders = new List<IPortraitOverlayProvider>();
        private static readonly List<IInspectorSkinProvider> InspectorProviders = new List<IInspectorSkinProvider>();
        private static readonly List<IGizmoOverrideProvider> GizmoProviders = new List<IGizmoOverrideProvider>();
        private static readonly HashSet<Type> LoggedFailures = new HashSet<Type>();

        public static void RegisterPortraitOverlayProvider(IPortraitOverlayProvider provider)
        {
            Register(PortraitProviders, provider, delegate(IPortraitOverlayProvider p) { return p.Priority; });
        }

        public static bool UnregisterPortraitOverlayProvider(IPortraitOverlayProvider provider)
        {
            return Unregister(PortraitProviders, provider);
        }

        public static void RegisterInspectorSkinProvider(IInspectorSkinProvider provider)
        {
            Register(InspectorProviders, provider, delegate(IInspectorSkinProvider p) { return p.Priority; });
        }

        public static bool UnregisterInspectorSkinProvider(IInspectorSkinProvider provider)
        {
            return Unregister(InspectorProviders, provider);
        }

        public static void RegisterGizmoOverrideProvider(IGizmoOverrideProvider provider)
        {
            Register(GizmoProviders, provider, delegate(IGizmoOverrideProvider p) { return p.Priority; });
        }

        public static bool UnregisterGizmoOverrideProvider(IGizmoOverrideProvider provider)
        {
            return Unregister(GizmoProviders, provider);
        }

        public static void DrawPortraitOverlays(Pawn pawn, Rect rect)
        {
            if (pawn == null)
            {
                return;
            }

            List<IPortraitOverlayProvider> providers = SnapshotIfAny(PortraitProviders);
            if (providers == null)
            {
                return;
            }

            MindExpansionUiState state = MindExpansionUiState.Capture();
            try
            {
                for (int i = 0; i < providers.Count; i++)
                {
                    try
                    {
                        providers[i].DrawPortraitOverlay(pawn, rect);
                    }
                    catch (Exception ex)
                    {
                        ReportFailure(providers[i].GetType(), ex);
                    }
                }
            }
            finally
            {
                state.Restore();
            }
        }

        public static void DrawInspectorSkins(ISelectable selected, Rect rect)
        {
            if (selected == null)
            {
                return;
            }

            List<IInspectorSkinProvider> providers = SnapshotIfAny(InspectorProviders);
            if (providers == null)
            {
                return;
            }

            MindExpansionUiState state = MindExpansionUiState.Capture();
            try
            {
                for (int i = 0; i < providers.Count; i++)
                {
                    try
                    {
                        providers[i].DrawInspectorSkin(selected, rect);
                    }
                    catch (Exception ex)
                    {
                        ReportFailure(providers[i].GetType(), ex);
                    }
                }
            }
            finally
            {
                state.Restore();
            }
        }

        public static IEnumerable<Gizmo> ApplyGizmoOverrides(Pawn pawn, IEnumerable<Gizmo> gizmos)
        {
            if (pawn == null || gizmos == null)
            {
                return gizmos;
            }

            List<IGizmoOverrideProvider> providers = SnapshotIfAny(GizmoProviders);
            if (providers == null)
            {
                return gizmos;
            }

            List<Gizmo> modified = new List<Gizmo>(gizmos);
            for (int i = 0; i < providers.Count; i++)
            {
                try
                {
                    providers[i].OverrideGizmos(pawn, modified);
                }
                catch (Exception ex)
                {
                    ReportFailure(providers[i].GetType(), ex);
                }
            }

            return modified;
        }

        private static void Register<T>(List<T> list, T provider, Func<T, int> priority) where T : class
        {
            if (provider == null)
            {
                return;
            }

            lock (Sync)
            {
                if (list.Contains(provider))
                {
                    return;
                }

                list.Add(provider);
                list.Sort(delegate(T a, T b) { return priority(b).CompareTo(priority(a)); });
            }
        }

        private static bool Unregister<T>(List<T> list, T provider) where T : class
        {
            if (provider == null)
            {
                return false;
            }

            lock (Sync)
            {
                return list.Remove(provider);
            }
        }

        private static List<T> SnapshotIfAny<T>(List<T> source)
        {
            lock (Sync)
            {
                if (source.Count == 0)
                {
                    return null;
                }

                return new List<T>(source);
            }
        }

        private static void ReportFailure(Type providerType, Exception ex)
        {
            bool log;
            lock (Sync)
            {
                log = LoggedFailures.Add(providerType);
            }

            if (log)
            {
                Log.Error(MindExpansionText.T(
                    "ME_Log_ProviderFailed",
                    providerType.Name,
                    ex.GetType().Name,
                    ex.Message));
            }
        }
    }
}

namespace MindExpansion
{
    internal struct MindExpansionUiState
    {
        private GameFont font;
        private TextAnchor anchor;
        private bool wordWrap;
        private Color color;
        private Color backgroundColor;
        private Color contentColor;

        public static MindExpansionUiState Capture()
        {
            return new MindExpansionUiState
            {
                font = Text.Font,
                anchor = Text.Anchor,
                wordWrap = Text.WordWrap,
                color = GUI.color,
                backgroundColor = GUI.backgroundColor,
                contentColor = GUI.contentColor
            };
        }

        public void Restore()
        {
            Text.Font = font;
            Text.Anchor = anchor;
            Text.WordWrap = wordWrap;
            GUI.color = color;
            GUI.backgroundColor = backgroundColor;
            GUI.contentColor = contentColor;
        }
    }
}
