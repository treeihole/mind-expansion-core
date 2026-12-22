using Verse;

namespace MindExpansion
{
    /// <summary>
    /// Optional per-hediff symptom contract. Core never keeps a registry of sources;
    /// it reads the hediffs currently on the pawn and combines their declarations.
    /// </summary>
    public interface IMindExpansionSymptom
    {
        int SymptomPriority { get; }
        bool ProvidesLucidObserver { get; }
        bool RestrictsAutonomousActions { get; }
        bool ProvidesAbnormalActivity { get; }
        string CurrentSituationMonologueKey { get; }
    }

    public struct MindExpansionSymptomState
    {
        public bool LucidObserver;
        public bool RestrictsActions;
        public bool AbnormalActivity;
        public int Priority;
        public string MonologueKey;
    }
}
