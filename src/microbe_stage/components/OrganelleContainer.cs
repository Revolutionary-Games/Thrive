namespace Components;

using System;
using System.Collections.Generic;
using System.Linq;
using Arch.Core;
using Arch.Core.Extensions;
using Godot;
using SharedBase.Archive;
using Systems;

/// <summary>
///   Entity that contains <see cref="PlacedOrganelle"/>
/// </summary>
public struct OrganelleContainer : IArchivableComponent
{
    public const ushort SERIALIZATION_VERSION = 2;

    /// <summary>
    ///   Instances of all the organelles in this entity. This is saved but components are not saved. This means
    ///   that components are re-created when a save is loaded.
    /// </summary>
    public OrganelleLayout<PlacedOrganelle>? Organelles;

    public Dictionary<Enzyme, int>? AvailableEnzymes;

    /// <summary>
    ///   Breakdown of available toxin types rather than just the overall count in <see cref="AgentVacuoleCount"/>
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is nullable for now to avoid potential bugs when loading older saves.
    ///   </para>
    /// </remarks>
    public Dictionary<ToxinType, int>? AvailableToxinTypes;

    // The following few component vectors exist to allow access to update the state of a few organelle components
    // from various systems to update the visual state

    // TODO: maybe move these component caches to a separate component to reduce this component's size?
    /// <summary>
    ///   The slime jets attached to this microbe. JsonIgnore as the components add themselves to this list each
    ///   load (as they are recreated).
    /// </summary>
    public List<SlimeJetComponent>? SlimeJets;

    /// <summary>
    ///   Flagellum components that need to be animated when the cell is moving at top speed
    /// </summary>
    public List<MovementComponent>? ThrustComponents;

    // Note that this exists here for the potential future need that MicrobeMovementSystem will need to use cilia
    // and reduce the rotation rate if not enough ATP to rotate at full speed
    // ReSharper disable once CollectionNeverQueried.Global
    /// <summary>
    ///   Cilia components that need to be animated when the cell is rotating fast
    /// </summary>
    public List<CiliaComponent>? RotationComponents;

    /// <summary>
    ///   Actomyosin components that need to be animated when the cell *colony* is moving
    /// </summary>
    public List<ActomyosinComponent>? ActomyosinComponents;

    /// <summary>
    ///   Compound detections set by chemoreceptor organelles.
    /// </summary>
    public HashSet<(Compound Compound, float Range, float MinAmount, Color Colour)>? ActiveCompoundDetections;

    /// <summary>
    ///   Compound detections set by chemoreceptor organelles.
    /// </summary>
    public HashSet<(Species TargetSpecies, float Range, Color Colour)>? ActiveSpeciesDetections;

    /// <summary>
    ///   The number of agent vacuoles. Determines the time between toxin shots.
    /// </summary>
    public int AgentVacuoleCount;

    /// <summary>
    ///   How good this microbe is at breaking down iron (score is a sum of scores from all organelles)
    /// </summary>
    public int IronBreakdownEfficiency;

    /// <summary>
    ///   The slime jets with mucocyst
    /// </summary>
    public int MucocystCount;

    /// <summary>
    ///   How much the organelles provide radiation protection
    /// </summary>
    public int RadiationProtection;

    /// <summary>
    ///   Do the organelles provide hydrogen sulfide immunity
    /// </summary>
    public bool HydrogenSulfideProtection;

    /// <summary>
    ///   How many heat-collecting organelles this container has
    /// </summary>
    public int HeatCollection;

    /// <summary>
    ///   The microbe stores here the sum of capacity of all the current organelles. This is here to prevent anyone
    ///   from messing with this value if we used the Capacity from the CompoundBag for the calculations that use
    ///   this.
    /// </summary>
    public float OrganellesCapacity;

    /// <summary>
    ///   To simplify toxin calculations, toxicity is averaged over all the toxin vacuoles. The only alternative
    ///   would be to track per type the toxicity, and that would be quite a bit more difficult number to use and
    ///   would require a save upgrade step or a breakage point. For what are valid values here see:
    ///   <see cref="ToxinUpgrades.Toxicity"/>
    /// </summary>
    public float AverageToxinToxicity;

    public int HexCount;

    /// <summary>
    ///   Count of how many oxygen-using parts this cell has. Used, for example, to adjust different toxin damage in
    ///   relation to oxygen users.
    /// </summary>
    public int OxygenUsingOrganelles;

    /// <summary>
    ///   Lower values are faster rotation
    /// </summary>
    public float RotationSpeed;

    public bool HasSignalingAgent;

    public bool HasBindingAgent;

    public bool HasAxon;

    /// <summary>
    ///   Set true once all organelles are divided to not continuously run code that is triggered when a cell is ready
    ///   to reproduce.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is not saved so that the player cell can enable the editor when loading a save where the player is
    ///     ready to reproduce. If more code is added to be ran just once based on this flag, it needs to be made
    ///     sure that that code re-running after loading a save is not a problem.
    ///   </para>
    /// </remarks>
    public bool AllOrganellesDivided;

    /// <summary>
    ///   Reset this if the organelles are changed to make the <see cref="MicrobeVisualsSystem"/> recreate them
    /// </summary>
    public bool OrganelleVisualsCreated;

    /// <summary>
    ///   Reset this if organelles are changed. Otherwise, <see cref="SlimeJets"/> etc. variables won't work
    ///   correctly
    /// </summary>
    public bool OrganelleComponentsCached;

    /// <summary>
    ///   Internal variable used by the <see cref="MicrobeVisualsSystem"/> to only create wrapper nodes for missing
    ///   organelles and delete removed organelle visual subtrees
    /// </summary>
    public Dictionary<PlacedOrganelle, Node3D>? CreatedOrganelleVisuals;

    // TODO: maybe put the process list refresh variable here and a some new system to regenerate the process list?
    // instead of just doing it when changing the organelles?

    public ushort CurrentArchiveVersion => SERIALIZATION_VERSION;
    public ThriveArchiveObjectType ArchiveObjectType => ThriveArchiveObjectType.ComponentOrganelleContainer;

    public void WriteToArchive(ISArchiveWriter writer)
    {
        writer.Write(HasAxon);

        writer.WriteObjectOrNull(Organelles);

        if (AvailableEnzymes != null)
        {
            writer.WriteObject(AvailableEnzymes);
        }
        else
        {
            writer.WriteNullObject();
        }

        if (AvailableToxinTypes != null)
        {
            writer.WriteObject(AvailableToxinTypes);
        }
        else
        {
            writer.WriteNullObject();
        }

        writer.Write(AgentVacuoleCount);
        writer.Write(IronBreakdownEfficiency);
        writer.Write(MucocystCount);
        writer.Write(RadiationProtection);
        writer.Write(HydrogenSulfideProtection);
        writer.Write(HeatCollection);
        writer.Write(OrganellesCapacity);
        writer.Write(AverageToxinToxicity);
        writer.Write(HexCount);
        writer.Write(OxygenUsingOrganelles);
        writer.Write(RotationSpeed);
        writer.Write(HasSignalingAgent);
        writer.Write(HasBindingAgent);
    }
}

public static class OrganelleContainerHelpers
{
    private static readonly Lazy<Enzyme> Lipase = new(() =>
        SimulationParameters.Instance.GetEnzyme(Constants.LIPASE_ENZYME));

    public static OrganelleContainer ReadFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > OrganelleContainer.SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, OrganelleContainer.SERIALIZATION_VERSION);

        // For older versions, Multicellular species should not have had the Axon at all
        bool hasAxon;
        if (version < 2)
        {
            hasAxon = false;
        }
        else
        {
            hasAxon = reader.ReadBool();
        }

        return new OrganelleContainer
        {
            HasAxon = hasAxon,
            Organelles = reader.ReadObjectOrNull<OrganelleLayout<PlacedOrganelle>>(),
            AvailableEnzymes = reader.ReadObjectOrNull<Dictionary<Enzyme, int>>(),
            AvailableToxinTypes = reader.ReadObjectOrNull<Dictionary<ToxinType, int>>(),
            AgentVacuoleCount = reader.ReadInt32(),
            IronBreakdownEfficiency = reader.ReadInt32(),
            MucocystCount = reader.ReadInt32(),
            RadiationProtection = reader.ReadInt32(),
            HydrogenSulfideProtection = reader.ReadBool(),
            HeatCollection = reader.ReadInt32(),
            OrganellesCapacity = reader.ReadFloat(),
            AverageToxinToxicity = reader.ReadFloat(),
            HexCount = reader.ReadInt32(),
            OxygenUsingOrganelles = reader.ReadInt32(),
            RotationSpeed = reader.ReadFloat(),
            HasSignalingAgent = reader.ReadBool(),
            HasBindingAgent = reader.ReadBool(),
        };
    }

    /// <summary>
    ///   Returns the check result whether this microbe can digest the target (has the enzyme necessary).
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is different from <see cref="CellPropertiesHelpers.CanEngulfObject"/> because ingestibility and
    ///     digestibility are separate, you can engulf a walled cell but not digest it if you're missing the enzyme
    ///     required to do so.
    ///   </para>
    /// </remarks>
    public static DigestCheckResult CanDigestObject(this OrganelleContainer organelleContainer,
        ref Engulfable engulfable)
    {
        var enzyme = engulfable.RequisiteEnzymeToDigest;

        if (enzyme != null && organelleContainer.AvailableEnzymes?.ContainsKey(enzyme) != true)
            return DigestCheckResult.MissingEnzyme;

        return DigestCheckResult.Ok;
    }

    /// <summary>
    ///   Multiplier for how strongly a toxin affects a cell that has the given number of organelles producing that
    ///   same toxin type. Cells resist the toxins they produce themselves and each extra organelle increases that.
    /// </summary>
    /// <param name="sameToxinOrganelleCount">Number of organelles producing the affecting toxin type</param>
    /// <param name="resistancePerOrganelle">
    ///   Fraction of the effects resisted per organelle, see <see cref="IDifficulty.ToxinResistancePerOrganelle"/>
    /// </param>
    /// <returns>1 when there's no resistance, approaching 0 with more organelles</returns>
    public static float GetToxinResistanceMultiplier(int sameToxinOrganelleCount, float resistancePerOrganelle)
    {
        if (sameToxinOrganelleCount <= 0)
            return 1;

        return MathF.Pow(1 - Math.Clamp(resistancePerOrganelle, 0, 1), sameToxinOrganelleCount);
    }

    /// <summary>
    ///   Toxin effect multiplier for a cell with the given toxin types being hit by a toxin of the given type
    /// </summary>
    /// <param name="toxinTypes">The target's <see cref="OrganelleContainer.AvailableToxinTypes"/></param>
    /// <param name="toxinType">Type of the toxin affecting the target</param>
    /// <param name="resistancePerOrganelle">
    ///   Fraction of the effects resisted per organelle, see <see cref="IDifficulty.ToxinResistancePerOrganelle"/>
    /// </param>
    public static float GetToxinResistanceMultiplier(Dictionary<ToxinType, int>? toxinTypes, ToxinType toxinType,
        float resistancePerOrganelle)
    {
        if (toxinTypes == null || !toxinTypes.TryGetValue(toxinType, out var count))
            return 1;

        return GetToxinResistanceMultiplier(count, resistancePerOrganelle);
    }

    /// <summary>
    ///   Calculates the toxin damage multiplier for an engulfer digesting a cell containing toxins
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     All toxin types are stored as the same compound, so the prey's toxin organelle counts per type are used to
    ///     estimate what its stored toxin consists of. Each part is then reduced by how well the engulfer resists that
    ///     toxin type.
    ///   </para>
    /// </remarks>
    /// <param name="engulferToxinTypes">The engulfer's <see cref="OrganelleContainer.AvailableToxinTypes"/></param>
    /// <param name="preyToxinTypes">The ingested cell's <see cref="OrganelleContainer.AvailableToxinTypes"/></param>
    /// <param name="resistancePerOrganelle">
    ///   Fraction of the effects resisted per organelle, see <see cref="IDifficulty.ToxinResistancePerOrganelle"/>
    /// </param>
    /// <returns>Value between 0 and 1, 1 when nothing is resisted</returns>
    public static float CalculateIngestedToxinDamageMultiplier(Dictionary<ToxinType, int>? engulferToxinTypes,
        Dictionary<ToxinType, int>? preyToxinTypes, float resistancePerOrganelle)
    {
        if (engulferToxinTypes == null || engulferToxinTypes.Count < 1 || preyToxinTypes == null ||
            preyToxinTypes.Count < 1)
        {
            return 1;
        }

        int totalPreyToxinOrganelles = 0;
        float weightedMultiplier = 0;

        foreach (var preyToxin in preyToxinTypes)
        {
            if (preyToxin.Value <= 0)
                continue;

            totalPreyToxinOrganelles += preyToxin.Value;
            weightedMultiplier += preyToxin.Value *
                GetToxinResistanceMultiplier(engulferToxinTypes, preyToxin.Key, resistancePerOrganelle);
        }

        if (totalPreyToxinOrganelles <= 0)
            return 1;

        return weightedMultiplier / totalPreyToxinOrganelles;
    }

    /// <summary>
    ///   Returns true if the given organelles can enter binding mode. Multicellular species can't attach random
    ///   cells to themselves anymore.
    /// </summary>
    public static bool CanBind(this ref OrganelleContainer organelleContainer, ref SpeciesMember species)
    {
        return species.Species is MicrobeSpecies && organelleContainer.HasBindingAgent;
    }

    public static bool CanBind(this ref OrganelleContainer organelleContainer, Species species)
    {
        return species is MicrobeSpecies && organelleContainer.HasBindingAgent;
    }

    /// <summary>
    ///   Returns true if this entity can bind with the target
    /// </summary>
    public static bool CanBindWith(this ref OrganelleContainer organelleContainer, Species ourSpecies,
        Entity other)
    {
        // Can only bind with microbes
        if (!other.IsAliveAndHas<MicrobeSpeciesMember>())
            return false;

        // Things with missing binding agents can't bind (this is just an extra safety check and an excuse to make
        // organelleContainer parameter be actually used)
        if (!organelleContainer.HasBindingAgent)
            return false;

        // Cannot hijack the player
        if (other.Has<PlayerMarker>())
            return false;

        // Cannot bind with other species (this explicitly doesn't use the ID check as this is a pretty important
        // thing to never go wrong by binding a cell that shouldn't be bound to)
        if (other.Get<MicrobeSpeciesMember>().Species != ourSpecies)
            return false;

        // Cannot hijack other colonies (TODO: yet)
        if (other.Has<MicrobeColony>() || other.Has<MicrobeColonyMember>())
            return false;

        // Can't bind with dead things
        if (other.Get<Health>().Dead)
            return false;

        // Other must have membrane created (but not absolutely necessarily up to date)
        if (other.Get<CellProperties>().CreatedMembrane == null)
            return false;

        return true;
    }

    public static bool CanUnbind(this ref OrganelleContainer organelleContainer, ref SpeciesMember species,
        in Entity entity, bool forcedUnbind, bool verboseErrors = false)
    {
        bool partOfColony = entity.Has<MicrobeColony>() || entity.Has<MicrobeColonyMember>();

        // Multicellular species can be forced to disband
        if (forcedUnbind && partOfColony)
            return true;

        var result = species.Species is MicrobeSpecies && partOfColony;

        if (verboseErrors && !result)
        {
            GD.Print($"OrganelleContainer: cannot unbind, species type is: {species.Species.GetType().Name}, " +
                $"part of colony: {partOfColony}");
        }

        return result;
    }

    /// <summary>
    ///   Creates the placed organelles from a cell definition and calculates the layout statistics
    /// </summary>
    /// <param name="container">The container to set up</param>
    /// <param name="cellDefinition">Definition to get the organelles from</param>
    /// <param name="totalSpecializationBonus">
    ///   Total specialization of the cell (including adjacency and the organism size penalty when relevant), needs
    ///   to match <see cref="SpecializationFactor.TotalSpecializationBonus"/>
    /// </param>
    /// <param name="workMemory1">Temporary memory for hex calculations</param>
    /// <param name="workMemory2">Second temporary memory for hex calculations</param>
    public static void CreateOrganelleLayout(this ref OrganelleContainer container, ICellDefinition cellDefinition,
        float totalSpecializationBonus, List<Hex> workMemory1, List<Hex> workMemory2)
    {
        // Set an initial rotation rate that will be reset after this is properly calculated
        container.RotationSpeed = 0.5f;

        container.Organelles?.Clear();

        container.Organelles ??= new OrganelleLayout<PlacedOrganelle>();

        foreach (var organelleTemplate in cellDefinition.ModifiableOrganelles)
        {
            container.Organelles.AddFast(new PlacedOrganelle(organelleTemplate.Definition,
                organelleTemplate.Position,
                organelleTemplate.Orientation, organelleTemplate.ModifiableUpgrades)
            {
                // This status is reset after exiting the editor, but for completeness copy it
                IsEndosymbiont = organelleTemplate.IsEndosymbiont,
            }, workMemory1, workMemory2);
        }

        container.CalculateOrganelleLayoutStatistics(totalSpecializationBonus);

        container.AllOrganellesDivided = false;

        // Reset this to notify the visuals system that it needs to check the new changed organelles
        container.OrganelleVisualsCreated = false;
    }

    /// <summary>
    ///   Resets a created layout of organelles on an existing microbe. This variant exists as this can perform
    ///   some extra operations not yet valid when initially creating a layout.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This doesn't apply <see cref="MicrobeEnvironmentalEffects"/> to <see cref="BioProcesses"/> that is done
    ///     separately (on spawn for microbes other than the player)
    ///   </para>
    /// </remarks>
    public static void ResetOrganelleLayout(this ref OrganelleContainer container,
        ref CompoundStorage storageToUpdate, ref BioProcesses bioProcessesToUpdate,
        ref SpecializationFactor specializationFactor, ref readonly MicrobeEnvironmentalEffects effectsToRead,
        in Entity entity, ICellDefinition cellDefinition, Species baseReproductionCostFrom,
        IWorldSimulation worldSimulation, List<Hex> workMemory1, List<Hex> workMemory2)
    {
        container.CreateOrganelleLayout(cellDefinition, specializationFactor.TotalSpecializationBonus, workMemory1,
            workMemory2);
        container.UpdateEngulfingSizeData(ref entity.Get<Engulfer>(), ref entity.Get<Engulfable>(),
            cellDefinition.IsBacteria);

        // Remove endosymbiont info as organelles were cleared
        if (entity.Has<TemporaryEndosymbiontInfo>())
        {
            entity.Get<TemporaryEndosymbiontInfo>().Clear();
        }

        // Clear light information if the entity has lights, newly added organelles will set things right
        if (entity.Has<EntityLight>())
        {
            ref var lights = ref entity.Get<EntityLight>();
            lights.DisableAllLights();
        }

        // Reproduction progress is lost
        container.AllOrganellesDivided = false;

        ref var reproduction = ref entity.Get<ReproductionStatus>();
        reproduction.SetupRequiredBaseReproductionCompounds(baseReproductionCostFrom);

        // Unbind if a colony's master cell removed its binding agent.
        if (!container.HasBindingAgent && entity.Has<MicrobeColony>())
        {
            var recorder = worldSimulation.StartRecordingEntityCommands();
            if (!MicrobeColonyHelpers.UnbindAll(entity, recorder, true, true))
            {
                GD.PrintErr("Failed to unbind all cells when lead cell removed binding agent on organelles edit");
            }

            worldSimulation.FinishRecordingEntityCommands(recorder);
        }

        ref var status = ref entity.Get<MicrobeStatus>();

        // Make chemoreception update happen immediately in case the settings changed so that new information is
        // used earlier
        status.TimeUntilChemoreceptionUpdate = 0;

        if (entity.Has<MulticellularSpeciesMember>())
        {
            ref var growth = ref entity.Get<MulticellularGrowth>();

            growth.ResetMulticellularProgress(entity, worldSimulation);
        }

        container.UpdateCompoundBagStorageFromOrganelles(ref storageToUpdate,
            specializationFactor.TotalSpecializationBonus);

        container.RecalculateOrganelleBioProcesses(ref bioProcessesToUpdate);

        // Update this environmental effect data
        bioProcessesToUpdate.OverallSpeedModifier = effectsToRead.ProcessSpeedModifier;

        // Rescale health in case max health changed (for example, the player picked a new membrane)
        ref var health = ref entity.Get<Health>();
        if (!health.Dead && health.CurrentHealth > 0 && health.MaxHealth > 0)
        {
            health.RescaleMaxHealth(HealthHelpers.CalculateMicrobeHealth(cellDefinition.MembraneType,
                cellDefinition.MembraneRigidity, in effectsToRead));
        }
    }

    /// <summary>
    ///   Marks that the organelles have changed. Has to be called for things to be refreshed.
    /// </summary>
    public static void OnOrganellesChanged(this ref OrganelleContainer container, ref CompoundStorage storage,
        ref BioProcesses bioProcesses, ref Engulfer engulfer, ref Engulfable engulfable,
        ref CellProperties cellProperties, ref SpecializationFactor specializationFactor)
    {
        container.OrganelleVisualsCreated = false;
        container.OrganelleComponentsCached = false;

        // This includes any relevant adjacency effects
        var totalSpecializationBonus = specializationFactor.TotalSpecializationBonus;

        container.CalculateOrganelleLayoutStatistics(totalSpecializationBonus);
        container.UpdateEngulfingSizeData(ref engulfer, ref engulfable, cellProperties.IsBacteria);
        container.UpdateCompoundBagStorageFromOrganelles(ref storage, totalSpecializationBonus);

        container.RecalculateOrganelleBioProcesses(ref bioProcesses);
    }

    public static void RecalculateOrganelleBioProcesses(this ref OrganelleContainer container,
        ref BioProcesses bioProcesses)
    {
        if (container.Organelles != null)
        {
            ProcessSystem.ComputeActiveProcessList(container.Organelles.Organelles, ref bioProcesses.ActiveProcesses);
        }
    }

    /// <summary>
    ///   Returns a list of tuples, representing all possible compound targets. These are not all clouds that the
    ///   microbe can smell using the instanced organelles that add chemoreception capability;
    ///   only the best candidate of each compound type.
    /// </summary>
    /// <param name="container">The current organelles to use</param>
    /// <param name="entity">
    ///   Entity doing the smelling, this is required to perform a check for microbe colony membership and access
    ///   that data so this method may need to traverse quite a lot of data.
    /// </param>
    /// <param name="position">The position the smelling entity is at</param>
    /// <param name="clouds">CompoundCloudSystem to scan</param>
    /// <returns>
    ///   A list of tuples. Each tuple contains the type of compound, the color of the line (if any needs to be
    ///   drawn), and the location where the compound is located.
    /// </returns>
    public static List<(Compound Compound, Color Colour, Vector3 Target)>? PerformCompoundDetection(
        this ref OrganelleContainer container, in Entity entity, Vector3 position,
        IReadonlyCompoundClouds clouds)
    {
        HashSet<(Compound Compound, float Range, float MinAmount, Color Colour)> collectedUniqueCompoundDetections;

        // Colony lead cell uses all the chemoreceptors in the colony to make them all work
        if (entity.Has<MicrobeColony>())
        {
            ref var colony = ref entity.Get<MicrobeColony>();
            var collected = colony.CollectUniqueCompoundDetections();

            if (collected == null)
                return null;

            collectedUniqueCompoundDetections = collected;
        }
        else
        {
            if (container.ActiveCompoundDetections == null)
                return null;

            collectedUniqueCompoundDetections = container.ActiveCompoundDetections;
        }

        var detections = new List<(Compound Compound, Color Colour, Vector3 Target)>();

        foreach (var (compound, range, minAmount, colour) in collectedUniqueCompoundDetections)
        {
            var detectedCompound = clouds.FindCompoundNearPoint(position, compound, range, minAmount);

            if (detectedCompound != null)
            {
                detections.Add((compound, colour, detectedCompound.Value));
            }
        }

        return detections;
    }

    public static List<(Species Species, Entity Entity, Color Colour, Vector3 Target)>? PerformMicrobeDetections(
        this ref OrganelleContainer container, in Entity entity, Vector3 position,
        ISpeciesMemberLocationData microbePositionData)
    {
        HashSet<(Species Species, float Range, Color Colour)> collectedUniqueSpeciesDetections;

        if (entity.Has<MicrobeColony>())
        {
            ref var colony = ref entity.Get<MicrobeColony>();
            var collected = colony.CollectUniqueSpeciesDetections();

            if (collected == null)
                return null;

            collectedUniqueSpeciesDetections = collected;
        }
        else
        {
            if (container.ActiveSpeciesDetections == null)
                return null;

            collectedUniqueSpeciesDetections = container.ActiveSpeciesDetections;
        }

        var detections = new List<(Species Species, Entity Entity, Color Colour, Vector3 Target)>();

        foreach (var (species, range, colour) in collectedUniqueSpeciesDetections)
        {
            if (microbePositionData.FindSpeciesNearPoint(position, species, range, out var foundEntity,
                    out var foundPosition))
            {
                detections.Add((species, foundEntity, colour, foundPosition));
            }
        }

        return detections;
    }

    public static void CalculateOrganelleLayoutStatistics(this ref OrganelleContainer container,
        float totalSpecializationBonus)
    {
        if (container.AvailableEnzymes == null)
        {
            container.AvailableEnzymes = new Dictionary<Enzyme, int>();
        }
        else
        {
            container.AvailableEnzymes.Clear();
        }

        // TODO: should the cached components (like slime jets) be cleared here? or is it better to keep the old
        // components around for a little bit?
        // container.SlimeJets?.Clear(); etc...

        container.OrganelleComponentsCached = false;

        // Cells have a minimum of at least one unit of lipase enzyme
        container.AvailableEnzymes[Lipase.Value] = 1;

        float rawToxicityValue = 0;

        container.AgentVacuoleCount = 0;
        container.AverageToxinToxicity = 0;
        container.IronBreakdownEfficiency = 0;
        container.MucocystCount = 0;
        container.OrganellesCapacity = 0;
        container.HasSignalingAgent = false;
        container.HasBindingAgent = false;
        container.HasAxon = false;
        container.HydrogenSulfideProtection = false;
        container.HeatCollection = 0;
        container.OxygenUsingOrganelles = 0;
        container.RadiationProtection = 0;

        if (container.Organelles == null)
            throw new InvalidOperationException("Organelle list needs to be initialized first");

        if (container.AvailableToxinTypes == null)
        {
            container.AvailableToxinTypes = new Dictionary<ToxinType, int>();
        }
        else
        {
            container.AvailableToxinTypes.Clear();
        }

        container.HexCount = container.Organelles.HexCount;

        var organelles = container.Organelles;
        int count = organelles.Count;

        for (int i = 0; i < count; ++i)
        {
            var organelle = organelles[i];
            var organelleDefinition = organelle.Definition;

            if (organelleDefinition.IsOxygenMetabolism)
                ++container.OxygenUsingOrganelles;

            var components = organelle.Components;
            int componentCount = components.Count;

            for (int j = 0; j < componentCount; ++j)
            {
                var organelleComponent = components[j];

                if (organelleComponent is AgentVacuoleComponent)
                {
                    ++container.AgentVacuoleCount;

                    // Keep track of specific toxin types
                    var toxinType = organelle.Upgrades.GetToxinTypeFromUpgrades();

                    container.AvailableToxinTypes.TryGetValue(toxinType, out var existing);
                    container.AvailableToxinTypes[toxinType] = existing + 1;

                    if (organelle.Upgrades?.CustomUpgradeData is ToxinUpgrades toxinUpgrades)
                    {
                        rawToxicityValue += toxinUpgrades.Toxicity;
                    }
                }
                else if (organelleComponent is SlimeJetComponent slimeJetComponent)
                {
                    if (slimeJetComponent.IsMucocyst)
                    {
                        ++container.MucocystCount;
                    }
                    else
                    {
                        container.SlimeJets ??= new List<SlimeJetComponent>();
                        container.SlimeJets.Add(slimeJetComponent);
                    }
                }
                else if (organelleComponent is MovementComponent thrustComponent)
                {
                    container.ThrustComponents ??= new List<MovementComponent>();
                    container.ThrustComponents.Add(thrustComponent);
                }
                else if (organelleComponent is CiliaComponent rotationComponent)
                {
                    container.RotationComponents ??= new List<CiliaComponent>();
                    container.RotationComponents.Add(rotationComponent);
                }
                else if (organelleComponent is ActomyosinComponent actomyosinComponent)
                {
                    container.ActomyosinComponents ??= new List<ActomyosinComponent>();
                    container.ActomyosinComponents.Add(actomyosinComponent);
                }
            }

            if (organelleDefinition.HasAxonFeature)
                container.HasAxon = true;

            if (organelleDefinition.HasSignalingFeature)
                container.HasSignalingAgent = true;

            if (organelleDefinition.HasBindingFeature)
                container.HasBindingAgent = true;

            if (organelleDefinition.HasHydrogenSulfideProtection)
                container.HydrogenSulfideProtection = true;

            if (organelleDefinition.HasRadiationProtection)
                ++container.RadiationProtection;

            // TODO: should prokaryotic parts give more heat collecting here?
            if (organelleDefinition.HasHeatCollection)
                ++container.HeatCollection;

            container.IronBreakdownEfficiency += organelleDefinition.IronBreakdownEfficiency;

            container.OrganellesCapacity +=
                MicrobeInternalCalculations.GetNominalCapacityForOrganelle(organelleDefinition,
                    organelle.Upgrades, totalSpecializationBonus);

            var enzymes = organelle.GetEnzymes();

            if (enzymes.Count > 0)
            {
                foreach (var enzyme in enzymes)
                {
                    // Filter out invalid enzyme values
                    if (enzyme.Value <= 0)
                    {
                        if (enzyme.Value < 0)
                        {
                            GD.PrintErr("Enzyme amount in organelle is negative");
                        }

                        continue;
                    }

                    container.AvailableEnzymes.TryGetValue(enzyme.Key, out var existing);
                    container.AvailableEnzymes[enzyme.Key] = existing + enzyme.Value;
                }
            }
        }

        container.AverageToxinToxicity = rawToxicityValue / container.AgentVacuoleCount;
    }

    public static void UpdateEngulfingSizeData(this ref OrganelleContainer container,
        ref Engulfer engulfer, ref Engulfable engulfable, bool isBacteria)
    {
        float multiplier = 1;

        // Eukaryotic size increase to buff engulfing to match the visual size
        if (!isBacteria)
        {
            multiplier = Constants.EUKARYOTIC_ENGULF_SIZE_MULTIPLIER;
        }

        engulfer.EngulfingSize = container.HexCount * multiplier;
        engulfer.EngulfStorageSize = container.HexCount * multiplier;

        engulfable.BaseEngulfSize = container.HexCount * multiplier;
    }

    /// <summary>
    ///   Updates the <see cref="CompoundBag"/> of a microbe to account for changes in organelles.
    /// </summary>
    /// <param name="container">Organelle data</param>
    /// <param name="compoundStorage">Target compound storage to update</param>
    /// <param name="totalSpecializationBonus">Bonus modifier from cell specialization, plus adjacency effects</param>
    public static void UpdateCompoundBagStorageFromOrganelles(this ref OrganelleContainer container,
        ref CompoundStorage compoundStorage, float totalSpecializationBonus)
    {
        if (container.Organelles == null)
            throw new InvalidOperationException("Organelle list needs to be initialized first");

        var compounds = compoundStorage.Compounds;

        compounds.NominalCapacity = container.OrganellesCapacity;

        MicrobeInternalCalculations.UpdateSpecificCapacities(compounds, container.Organelles.Organelles,
            totalSpecializationBonus);
    }

    /// <summary>
    ///   Finds the organelle components that are needed from the outside of the organelles and stores them in the
    ///   lists in the container component. Updated by a system after
    /// </summary>
    public static void FetchLayoutOrganelleComponents(this ref OrganelleContainer container)
    {
        container.SlimeJets?.Clear();
        container.ThrustComponents?.Clear();
        container.RotationComponents?.Clear();
        container.ActomyosinComponents?.Clear();

        // This method can be safely called again if this happened to run too early
        if (container.Organelles == null)
            return;

        foreach (var organelle in container.Organelles)
        {
            foreach (var organelleComponent in organelle.Components)
            {
                if (organelleComponent is SlimeJetComponent slimeJetComponent)
                {
                    if (!slimeJetComponent.IsMucocyst)
                    {
                        container.SlimeJets ??= new List<SlimeJetComponent>();
                        container.SlimeJets.Add(slimeJetComponent);
                    }
                }
                else if (organelleComponent is MovementComponent thrustComponent)
                {
                    container.ThrustComponents ??= new List<MovementComponent>();
                    container.ThrustComponents.Add(thrustComponent);
                }
                else if (organelleComponent is CiliaComponent rotationComponent)
                {
                    container.RotationComponents ??= new List<CiliaComponent>();
                    container.RotationComponents.Add(rotationComponent);
                }
                else if (organelleComponent is ActomyosinComponent actomyosinComponent)
                {
                    container.ActomyosinComponents ??= new List<ActomyosinComponent>();
                    container.ActomyosinComponents.Add(actomyosinComponent);
                }
            }
        }

        container.OrganelleComponentsCached = true;
    }

    /// <summary>
    ///   Calculates the reproduction progress for a cell, used to show how close the player is getting to
    ///   the editor.
    /// </summary>
    /// <returns>The total reproduction progress</returns>
    public static float CalculateReproductionProgress(this ref OrganelleContainer organelleContainer,
        ref ReproductionStatus reproductionStatus, ref SpeciesMember speciesMember, in Entity entity,
        CompoundBag storedCompounds, WorldGenerationSettings worldSettings,
        Dictionary<Compound, float> gatheredCompounds, Dictionary<Compound, float> totalCompounds)
    {
        // Calculate total compounds needed to split all organelles
        organelleContainer.CalculateTotalReproductionCompounds(entity, speciesMember.Species, totalCompounds);

        // Calculate how many compounds the cell already has absorbed to grow
        organelleContainer.CalculateAlreadyAbsorbedCompounds(ref entity.Get<ReproductionStatus>(),
            entity, speciesMember.Species, gatheredCompounds);

        // Add the currently held compounds, but only if configured as this can be pretty confusing for players
        // to have the bars in ready to reproduce state for a while before the time limited reproduction actually
        // catches up
        if (Constants.ALWAYS_SHOW_STORED_COMPOUNDS_IN_REPRODUCTION_PROGRESS ||
            !worldSettings.LimitReproductionCompoundUseSpeed)
        {
            foreach (var key in gatheredCompounds.Keys.ToList())
            {
                float value = Math.Max(0.0f, storedCompounds.GetCompoundAmount(key) -
                    Constants.ORGANELLE_GROW_STORAGE_MUST_HAVE_AT_LEAST);

                if (value > 0)
                {
                    float existing = gatheredCompounds[key];

                    // Only up to the total needed
                    float total = totalCompounds[key];

                    gatheredCompounds[key] = Math.Min(total, existing + value);
                }
            }
        }

        float totalFraction = 0;

        foreach (var entry in totalCompounds)
        {
            if (gatheredCompounds.TryGetValue(entry.Key, out var gathered) && entry.Value != 0)
                totalFraction += gathered / entry.Value;
        }

        return totalFraction / totalCompounds.Count;
    }

    /// <summary>
    ///   Calculates total compounds needed for a cell to reproduce, used by calculateReproductionProgress to
    ///   calculate the fraction done.
    /// </summary>
    public static void CalculateTotalReproductionCompounds(this ref OrganelleContainer organelleContainer,
        in Entity entity, Species species, Dictionary<Compound, float> result)
    {
        // Multicellular species need to show their total body plan compounds. Other cells and even colonies just
        // use the normal progress calculation for a single cell.
        if (entity.Has<MulticellularGrowth>())
        {
            ref var growth = ref entity.Get<MulticellularGrowth>();

            // TODO: check that this is set to null in all the right places
            if (growth.TotalNeededForMulticellularGrowth == null)
            {
                // If this entity has a multicellular growth, it must be a multicellular species.
                // This already adds base reproduction cost, so we don't add it again in this method.
                growth.CalculateTotalBodyPlanCompounds((MulticellularSpecies)species);
            }

            result.Clear();

            result.Merge(growth.TotalNeededForMulticellularGrowth ??
                throw new Exception("Total body plan compounds calculation failed"));

            return;
        }

        organelleContainer.CalculateNonDuplicateOrganelleInitialCompositionTotals(result);

        result.Merge(species.BaseReproductionCost);
    }

    public static void CalculateNonDuplicateOrganelleInitialCompositionTotals(
        this ref OrganelleContainer organelleContainer, Dictionary<Compound, float> result)
    {
        if (organelleContainer.Organelles == null)
            throw new InvalidOperationException("OrganelleContainer must be initialized first");

        result.Clear();

        foreach (var organelle in organelleContainer.Organelles)
        {
            if (organelle.IsDuplicate)
                continue;

            result.Merge(organelle.Definition.InitialComposition);
        }
    }

    /// <summary>
    ///   Calculates how much compounds organelles have already absorbed
    /// </summary>
    public static void CalculateAlreadyAbsorbedCompounds(this ref OrganelleContainer organelleContainer,
        ref ReproductionStatus baseReproductionInfo,
        in Entity entity, Species species, Dictionary<Compound, float> result)
    {
        if (organelleContainer.Organelles == null)
            throw new InvalidOperationException("OrganelleContainer must be initialized first");

        result.Clear();

        var organelles = organelleContainer.Organelles;
        int count = organelles.Count;

        for (int i = 0; i < count; ++i)
        {
            var organelle = organelles[i];

            if (organelle.IsDuplicate)
                continue;

            if (organelle.WasSplit)
            {
                // Organelles are reset on split, so we use the full
                // cost as the gathered amount
                result.Merge(organelle.Definition.InitialComposition);
                continue;
            }

            organelle.CalculateAbsorbedCompounds(result);
        }

        if (entity.Has<MulticellularGrowth>())
        {
            ref var multicellularGrowth = ref entity.Get<MulticellularGrowth>();

            if (multicellularGrowth.CompoundsUsedForMulticellularGrowth != null)
                result.Merge(multicellularGrowth.CompoundsUsedForMulticellularGrowth);
        }
        else
        {
            // For single microbes the base reproduction cost needs to be calculated here
            baseReproductionInfo.CalculateAlreadyUsedBaseReproductionCompounds(species, result);
        }
    }

    public static float CalculateCellEntityWeight(int organelleCount)
    {
        return Constants.MICROBE_BASE_ENTITY_WEIGHT + organelleCount * Constants.ORGANELLE_ENTITY_WEIGHT;
    }

    public static float CalculateEffectiveActomyosinCount(this ref OrganelleContainer organelleContainer)
    {
#if DEBUG
        if (!organelleContainer.OrganelleComponentsCached)
        {
            GD.PrintErr("Cannot get actomyosin count for container without components cached yet");
        }
#endif

        var actomyosin = organelleContainer.ActomyosinComponents;
        if (actomyosin == null || actomyosin.Count < 1)
            return 0;

        // First actomyosin counts fully, and the other ones are then just a little effective
        return CellBodyPlanInternalCalculations.CalculateEffectiveActomyosinCount(actomyosin.Count);
    }
}
