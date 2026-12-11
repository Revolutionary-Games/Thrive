using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using AutoEvo;
using Godot;
using SharedBase.Archive;
using Xoshiro.PRNG64;

/// <summary>
///   All data regarding the game world of a Thrive playthrough
/// </summary>
/// <remarks>
///   <para>
///     In Leviathan this used to be the main class doing things,
///     but now this is just a collection of data regarding the world.
///   </para>
/// </remarks>
public class GameWorld : IArchivable
{
    public const ushort SERIALIZATION_VERSION = 4;

    /// <summary>
    ///   Stores some instances to be used between many different auto-evo runs
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This isn't saved and can be recreated at any time if necessary
    ///   </para>
    /// </remarks>
    public readonly AutoEvoGlobalCache AutoEvoGlobalCache;

    public UnlockProgress UnlockProgress = new();

    public WorldStatsTracker StatisticsTracker = new();

    public WorldGenerationSettings WorldSettings;

    /// <summary>
    ///   History of the world. Generations need to be inserted in order for this to work.
    /// </summary>
    public Dictionary<int, GenerationRecord> GenerationHistory = new();

    private uint speciesIdCounter;

    private Dictionary<uint, Species> worldSpecies = new();

    private Dictionary<double, List<GameEventDescription>> eventsLog = new();

    private Dictionary<Compound, float> eventCompoundModifiers = new();

    /// <summary>
    ///   This world's auto-evo run
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This isn't saved as this can be restarted after loading a save. But the contained external effects in the
    ///     run are saved.
    ///   </para>
    /// </remarks>
    private AutoEvoRun? autoEvo;

    /// <summary>
    ///   Creates a new world
    /// </summary>
    /// <param name="settings">Settings to generate the world with</param>
    /// <param name="startingSpecies">Starting species for the player</param>
    public GameWorld(WorldGenerationSettings settings, Species? startingSpecies = null) : this(settings)
    {
        var random = new XoShiRo256starstar(WorldSeed.Derive(settings.Seed, WorldSeed.Domain.WorldEvents));

        // Create timed effects for the world that happen when generations pass
        TimedEffects = new TimedWorldOperations();
        {
            // A limited photosynthesis-only compound production effects that were added as these are much simpler than
            // the full effect to get balanced well enough
            TimedEffects.RegisterEffect("photosynthesis_production", new PhotosynthesisProductionEffect(this));
            TimedEffects.RegisterEffect("volcanism", new VolcanismEffect(this));
            TimedEffects.RegisterEffect("ammonia_production", new AmmoniaProductionEffect(this));

            // This root only allocates seeds in registration order; each effect owns its runtime random stream.
            TimedEffects.RegisterEffect("nitrogen_control", new NitrogenControlEffect(this, random.Next64()));

            // Patch events. PatchEventsManager HAS to be the last one
            TimedEffects.RegisterEffect("global_glaciation_event",
                new GlobalGlaciationEvent(this, random.Next64()));
            TimedEffects.RegisterEffect("meteor_impact_event",
                new MeteorImpactEvent(this, random.Next64()));
            TimedEffects.RegisterEffect("underwater_vent_eruption",
                new UnderwaterVentEruptionEvent(this, random.Next64()));
            TimedEffects.RegisterEffect("runoff_event",
                new RunoffEvent(this, random.Next64()));
            TimedEffects.RegisterEffect("upwelling_event",
                new UpwellingEvent(this, random.Next64()));
            TimedEffects.RegisterEffect("current_dilution_event",
                new CurrentDilutionEvent(this, random.Next64()));
            TimedEffects.RegisterEffect("patch_events_manager",
                new PatchEventsManager(this, random.Next64()));

            TimedEffects.RegisterEffect("sulfide_consumption", new HydrogenSulfideConsumptionEffect(this));
            TimedEffects.RegisterEffect("compound_diffusion", new CompoundDiffusionEffect(this));
            TimedEffects.RegisterEffect("iron_oxidation", new IronOxidationEffect(this));

            TimedEffects.RegisterEffect("marine_snow", new MarineSnowDensityEffect(this));

            // Register glucose reduction
            TimedEffects.RegisterEffect("reduce_glucose", new GlucoseReductionEffect(this));
        }

        ApplyCompoundLevelToEvents(Compound.Hydrogensulfide, settings.HydrogenSulfideLevel,
            settings.CompoundLevelEffect);
        ApplyCompoundLevelToEvents(Compound.Glucose, settings.GlucoseLevel, settings.CompoundLevelEffect);
        ApplyCompoundLevelToEvents(Compound.Iron, settings.IronLevel, settings.CompoundLevelEffect);
        ApplyCompoundLevelToEvents(Compound.Ammonia, settings.AmmoniaLevel, settings.CompoundLevelEffect);
        ApplyCompoundLevelToEvents(Compound.Phosphates, settings.PhosphatesLevel, settings.CompoundLevelEffect);
        ApplyCompoundLevelToEvents(Compound.Radiation, settings.RadiationLevel, settings.CompoundLevelEffect);

        LightCycle.ApplyWorldSettings(settings);

        bool applyInitialTolerances = false;

        if (startingSpecies == null)
        {
            PlayerSpecies = CreatePlayerSpecies();
            applyInitialTolerances = true;
        }
        else
        {
            // Species generation are forced to be 1 (the default value) in case it is different
            // when in a fossilisation file.
            startingSpecies.Generation = 1;

            startingSpecies.BecomePlayerSpecies();
            startingSpecies.OnEdited();

            // Need to update the species ID in case it was different in a previous game
            startingSpecies.OnBecomePartOfWorld(GetNextSpeciesID());
            worldSpecies[startingSpecies.ID] = startingSpecies;

            PlayerSpecies = startingSpecies;

            // TODO: should initial environmental tolerances be modified?
        }

        if (!PlayerSpecies.PlayerSpecies)
            throw new Exception("PlayerSpecies flag for being player species is not set");

        Map = PatchMapGenerator.Generate(settings, PlayerSpecies);

        if (!Map.Verify())
            throw new ArgumentException("generated patch map with settings is not valid");

        // Apply initial populations
        Map.UpdateGlobalPopulations();

        if (applyInitialTolerances)
        {
            // Make player species tolerant to the patch conditions they are starting in
            SetSpeciesInitialTolerances(PlayerSpecies, Map, null, settings);
        }

        // Create the initial generation by adding only the player species
        var initialSpeciesRecord = new SpeciesRecordLite(PlayerSpecies.Population, (Species)PlayerSpecies.Clone());
        GenerationHistory.Add(0, new GenerationRecord(0,
            new Dictionary<uint, SpeciesRecordLite> { { PlayerSpecies.ID, initialSpeciesRecord } }));

        foreach (var entry in Map.Patches)
        {
            entry.Value.RecordSnapshot(false);
        }

        UnlockProgress.UnlockAll = !settings.Difficulty.OrganelleUnlocksEnabled;
    }

    /// <summary>
    ///   Blank world creation, only for loading saves
    /// </summary>
    private GameWorld(WorldGenerationSettings worldSettings)
    {
        WorldSettings = worldSettings;

        AutoEvoGlobalCache = new AutoEvoGlobalCache(WorldSettings);

        // This relies on save loading filling this in
        TimedEffects = null!;
    }

    public Species PlayerSpecies { get; private set; } = null!;

    public IReadOnlyDictionary<uint, Species> Species => worldSpecies;

    public PatchMap Map { get; private set; } = null!;

    /// <summary>
    ///   This probably needs to be changed to a huge precision number
    ///   depending on what timespans we'll end up using.
    /// </summary>
    public double TotalPassedTime { get; private set; }

    public TimedWorldOperations TimedEffects { get; private set; }

    public DayNightCycle LightCycle { get; private set; } = new();

    /// <summary>
    ///   The current external effects for the current auto-evo run. This is here to allow saving to work for them.
    ///   Don't add new effects through this, instead go through the run instead
    /// </summary>
    public List<ExternalEffect>? CurrentExternalEffects
    {
        get
        {
            if (autoEvo == null)
                return new List<ExternalEffect>();

            return autoEvo.ExternalEffects;
        }
        set
        {
            // Make sure there is an existing run, as that isn't saved, so when loading we need to create the run to
            // store things in it. Creating the run here doesn't interfere with it being started

            // We skip starting a run if the list of external effects would be empty anyway, as is the case
            // when loading a save made in the editor
            if (value == null || value.Count < 1)
            {
                autoEvo?.ExternalEffects.Clear();
                return;
            }

            CreateRunIfMissing();

            var effects = autoEvo!.ExternalEffects;

            effects.Clear();

            effects.AddRange(value);
        }
    }

    /// <summary>
    ///   Returns log of game events pertaining to the whole world.
    /// </summary>
    public IReadOnlyDictionary<double, List<GameEventDescription>> EventsLog => eventsLog;

    public ushort CurrentArchiveVersion => SERIALIZATION_VERSION;
    public ArchiveObjectType ArchiveObjectType => (ArchiveObjectType)ThriveArchiveObjectType.GameWorld;
    public bool CanBeReferencedInArchive => true;

    public static void SetInitialSpeciesProperties(MicrobeSpecies species, List<Hex> workMemory1, List<Hex> workMemory2)
    {
        species.IsBacteria = true;

        species.MembraneType = SimulationParameters.Instance.GetMembrane("single");

        species.Organelles.AddFast(new OrganelleTemplate(SimulationParameters.Instance.GetOrganelleType("cytoplasm"),
            new Hex(0, 0), 0), workMemory1, workMemory2);

        species.OnEdited();
    }

    public static void SetSpeciesInitialTolerances(Species species, PatchMap map, Patch? patch,
        WorldGenerationSettings worldSettings)
    {
        // The fallback shouldn't be necessary except in very special cases, so it is fine to allocate a lambda
        patch ??= map.CurrentPatch ??
            map.Patches.Values.FirstOrDefault(p => p.GetSpeciesSimulationPopulation(species) > 0);

        if (patch == null)
        {
            GD.PrintErr("Cannot set initial tolerances for species, no patch with population found");
            return;
        }

        if (species is MicrobeSpecies microbeSpecies)
        {
            species.ModifiableTolerances.CopyFrom(patch.GenerateTolerancesForMicrobe(microbeSpecies.Organelles,
                microbeSpecies.CellTypeSpecializationBonus));
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            species.ModifiableTolerances.CopyFrom(patch.GenerateTolerancesForMicrobe(
                multicellularSpecies.ModifiableEditorCells,
                multicellularSpecies.GetSizeCostMultiplier(worldSettings)));
        }
        else
        {
            // TODO: need to implement this once macroscopic has tolerances
            GD.PrintErr($"Cannot set initial tolerances from a species that is: {species.GetType().Name}");
        }
    }

    public static GameWorld ReadFromArchive(ISArchiveReader reader, ushort version, int referenceId)
    {
        if (version is > SERIALIZATION_VERSION or <= 0)
        {
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION);
        }

        var instance = new GameWorld(reader.ReadObject<WorldGenerationSettings>());

        reader.ReportObjectConstructorDone(instance, referenceId);

        reader.ReadObjectProperties(instance.UnlockProgress);
        reader.ReadObjectProperties(instance.StatisticsTracker);
        instance.LightCycle = reader.ReadObject<DayNightCycle>();

        instance.GenerationHistory = reader.ReadObject<Dictionary<int, GenerationRecord>>();
        instance.speciesIdCounter = reader.ReadUInt32();

        instance.worldSpecies = reader.ReadObject<Dictionary<uint, Species>>();
        instance.eventsLog = reader.ReadObject<Dictionary<double, List<GameEventDescription>>>();

        instance.PlayerSpecies = reader.ReadObject<Species>();
        instance.Map = reader.ReadObject<PatchMap>();
        instance.TimedEffects = reader.ReadObject<TimedWorldOperations>();

        instance.TotalPassedTime = reader.ReadDouble();

        instance.CurrentExternalEffects = reader.ReadObjectOrNull<List<ExternalEffect>>();

        if (instance.Map == null || instance.PlayerSpecies == null)
            throw new InvalidOperationException("Map or player species was not loaded correctly for a saved world");

        instance.LightCycle.CalculateDependentLightData(instance.WorldSettings);

        if (version < 2)
        {
            var random = new XoShiRo256starstar();

            instance.TimedEffects.RegisterEffect("runoff_event",
                new RunoffEvent(instance, random.Next64()));
            instance.TimedEffects.RegisterEffect("upwelling_event",
                new UpwellingEvent(instance, random.Next64()));
            instance.TimedEffects.RegisterEffect("current_dilution_event",
                new CurrentDilutionEvent(instance, random.Next64()));
            instance.TimedEffects.RegisterEffect("patch_events_manager",
                new PatchEventsManager(instance, random.Next64()));
        }

        if (version < 3)
        {
            instance.TimedEffects.RegisterEffect("ammonia_production", new AmmoniaProductionEffect(instance),
                false);
        }

        if (version >= 4)
        {
            instance.eventCompoundModifiers = reader.ReadObject<Dictionary<Compound, float>>();
        }

        return instance;
    }

    public void WriteToArchive(ISArchiveWriter writer)
    {
        writer.WriteObject(WorldSettings);

        writer.WriteObjectProperties(UnlockProgress);
        writer.WriteObjectProperties(StatisticsTracker);
        writer.WriteObject(LightCycle);

        writer.WriteObject(GenerationHistory);

        writer.Write(speciesIdCounter);
        writer.WriteObject(worldSpecies);
        writer.WriteObject(eventsLog);

        writer.WriteObject(PlayerSpecies);
        writer.WriteObject(Map);
        writer.WriteObject(TimedEffects);

        writer.Write(TotalPassedTime);

        writer.WriteObjectOrNull(CurrentExternalEffects);

        writer.WriteObject(eventCompoundModifiers);
    }

    /// <summary>
    ///   Takes care of processing everything in the world.
    /// </summary>
    public void Process(float delta)
    {
        LightCycle.Process(delta);
    }

    /// <summary>
    ///   Adds data for the current generation to a list of generation records.
    /// </summary>
    public void AddCurrentGenerationToHistory()
    {
        if (autoEvo?.Results == null)
        {
            GD.PrintErr("Auto-evo run not finished for adding to generation history");
            return;
        }

        var generation = PlayerSpecies.Generation - 1;
        var records = autoEvo.Results.GetSpeciesRecords();

        AddExtinctionRecordsForObsoleteSpecies(records, generation);

        GenerationHistory.Add(generation, new GenerationRecord(TotalPassedTime, records));
    }

    /// <summary>
    ///   Creates an empty species object
    /// </summary>
    public MicrobeSpecies NewMicrobeSpecies(string genus, string epithet)
    {
        var species = new MicrobeSpecies(GetNextSpeciesID(), genus, epithet);

        worldSpecies[species.ID] = species;
        return species;
    }

    /// <summary>
    ///   Creates the initial (player) species
    /// </summary>
    public MicrobeSpecies CreatePlayerSpecies()
    {
        var species = NewMicrobeSpecies("Primum", "thrivium");
        species.BecomePlayerSpecies();

        var workMemory1 = new List<Hex>();
        var workMemory2 = new List<Hex>();

        SetInitialSpeciesProperties(species, workMemory1, workMemory2);

        return species;
    }

    /// <summary>
    ///   Removes player status from <see cref="PlayerSpecies"/> and makes the given species the new player. Marks the
    ///   old species as obsolete (and deletes all populations).
    /// </summary>
    /// <param name="species">New player species</param>
    /// <param name="deleteOldPlayer">If false doesn't make the old player species unable to be used</param>
    /// <exception cref="ArgumentException">If the given species is currently the player species</exception>
    public void ReplacePlayerSpeciesWith(Species species, bool deleteOldPlayer = true)
    {
        if (ReferenceEquals(PlayerSpecies, species) || PlayerSpecies.ID == species.ID)
        {
            throw new ArgumentException("New and old player species are the same");
        }

        if (species.Obsolete)
            throw new ArgumentException("Cannot switch to an obsolete species");

        bool found = false;

        foreach (var existingSpecies in worldSpecies)
        {
            if (ReferenceEquals(species, existingSpecies.Value))
            {
                found = true;
                break;
            }
        }

        if (!found)
            GD.PrintErr("Player swapping to species object not present in the current world");

        var oldPlayer = PlayerSpecies;

        if (oldPlayer.Obsolete)
        {
            GD.PrintErr("Player species is already obsolete on switch");
        }

        GD.Print($"Switching player species from {oldPlayer.FormattedIdentifier} to {species.FormattedIdentifier}");

        if (deleteOldPlayer)
        {
            oldPlayer.Obsolete = true;

            // Remove all populations of the old species to make sure it is extinct
            oldPlayer.Population = 0;
            Map.RemoveAllPopulationsOf(oldPlayer);
        }

        species.BecomePlayerSpecies();
        PlayerSpecies = species;

        // Update the species generation to continue the game timeline from where it left off
        species.Generation = oldPlayer.Generation;
    }

    /// <summary>
    ///   Generates a few random species in all patches
    /// </summary>
    public void GenerateRandomSpeciesForFreeBuild(long seed = 0)
    {
        Random random;

        if (seed == 0)
        {
            random = new XoShiRo256starstar();
        }
        else
        {
            random = new XoShiRo256starstar(seed);
        }

        var workMemory = new MutationWorkMemory();

        foreach (var entry in Map.Patches)
        {
            int speciesToAdd = random.Next(1, 4);

            for (int i = 0; i < speciesToAdd; ++i)
            {
                int population = Constants.INITIAL_SPECIES_POPULATION +
                    random.Next(Constants.INITIAL_FREEBUILD_POPULATION_VARIANCE_MIN,
                        Constants.INITIAL_FREEBUILD_POPULATION_VARIANCE_MAX + 1);

                var randomSpecies = CommonMutationFunctions.GenerateRandomMicrobeSpecies(
                    NewMicrobeSpecies(string.Empty, string.Empty), entry.Value, workMemory, random);

                // Switch the species to the one generated by GenerateRandomSpecies
                worldSpecies[randomSpecies.ID] = randomSpecies;

                GenerationHistory[0].AllSpeciesData
                    .Add(randomSpecies.ID, new SpeciesRecordLite(population, randomSpecies));

                entry.Value.AddSpecies(randomSpecies, population);
            }
        }
    }

    /// <summary>
    ///   Simulate long-term world time passing
    /// </summary>
    public void OnTimePassed(double timePassed, bool throwOnError = false)
    {
        TotalPassedTime = CalculateNextTimeStep(timePassed);

        TimedEffects.OnTimePassed(timePassed, TotalPassedTime, throwOnError);
    }

    public double CalculateNextTimeStep(double timePassed)
    {
        return TotalPassedTime + timePassed * Constants.EDITOR_TIME_JUMP_MILLION_YEARS * 1000000;
    }

    /// <inheritdoc cref="RegisterAutoEvoCreatedSpecies"/>
    public void RegisterAutoEvoCreatedSpeciesIfNotAlready(Species species)
    {
        if (worldSpecies.Any(p => p.Value == species))
            return;

        RegisterAutoEvoCreatedSpecies(species);
    }

    /// <summary>
    ///   Registers a species created by auto-evo in this world. Updates the ID to ensure it is unique and valid for
    ///   this world.
    /// </summary>
    /// <param name="species">The species to register</param>
    public void RegisterAutoEvoCreatedSpecies(Species species)
    {
        if (worldSpecies.Any(p => p.Value == species))
            throw new ArgumentException("Species is already in this world");

        species.OnBecomePartOfWorld(GetNextSpeciesID());

#if DEBUG
        foreach (var existingSpecies in worldSpecies.Values)
        {
            if (existingSpecies.ID == species.ID)
            {
                throw new InvalidOperationException(
                    "Trying to add auto-evo species to world failed due to duplicate ID");
            }
        }
#endif

        worldSpecies[species.ID] = species;
    }

    /// <summary>
    ///   Checks if an auto-evo run for this world is finished, optionally starting one if not in-progress already
    /// </summary>
    public bool IsAutoEvoFinished(bool autostart = true)
    {
        if (autoEvo == null && autostart)
            CreateRunIfMissing();

        if (autoEvo != null && !autoEvo.Running && autostart)
            autoEvo.Start();

        if (autoEvo == null)
            return false;

        return autoEvo.Finished;
    }

    /// <summary>
    ///   Makes the current auto-evo run to run at full speed (all threads) until complete. If not active run does
    ///   nothing
    /// </summary>
    public void FinishAutoEvoRunAtFullSpeed()
    {
        if (autoEvo?.FullSpeed == false)
            autoEvo.FullSpeed = true;
    }

    public AutoEvoRun GetAutoEvoRun()
    {
        IsAutoEvoFinished();

        return autoEvo ?? throw new Exception("Auto evo run starting did not work");
    }

    /// <summary>
    ///   Stops and removes any auto-evo runs for this world
    /// </summary>
    /// <returns>True, when an auto-evo run was stopped and removed</returns>
    public bool ResetAutoEvoRun()
    {
        if (autoEvo != null)
        {
            autoEvo.Abort();
            autoEvo = null;
            return true;
        }

        return false;
    }

    /// <summary>
    ///   Adds an external population effect to a species in a specific patch
    /// </summary>
    /// <param name="species">Target species</param>
    /// <param name="constant">Change amount (constant part)</param>
    /// <param name="description">What caused the change</param>
    /// <param name="patch">The patch this effect affects.</param>
    /// <param name="immediate">
    ///   If true, applied immediately. Should only be used for the player dying
    /// </param>
    /// <param name="coefficient">Change amount (coefficient part)</param>
    public void AlterSpeciesPopulation(Species species, int constant, string description, Patch patch,
        bool immediate = false, float coefficient = 1)
    {
        // It sort of makes sense to allow coefficient 0 to force population to 0, that's why this check is here
        // now if this effect does nothing, then it is skipped
        if (constant == 0 && Math.Abs(coefficient - 1) < MathUtils.EPSILON)
            return;

        if (species == null)
            throw new ArgumentException("species is null");

        if (coefficient < 0)
            throw new ArgumentException("coefficient may not be negative");

        if (string.IsNullOrEmpty(description))
            throw new ArgumentException("May not be empty or null", nameof(description));

        // Immediate is only allowed to be used for the player dying
        if (immediate)
        {
            if (!species.PlayerSpecies)
                throw new ArgumentException("immediate effect is only for player dying");

            GD.Print($"Applying immediate population effect to {species.FormattedIdentifier}, constant: " +
                $"{constant}, coefficient: {coefficient}, reason: {description}");

            species.ApplyImmediatePopulationChange(constant, coefficient, patch);
        }

        CreateRunIfMissing();

        autoEvo!.AddExternalPopulationEffect(species, constant, coefficient, description, patch, immediate);
    }

    public bool HasExternalEffectForSpecies(Species species, bool negativeOnly)
    {
        if (autoEvo == null)
            return false;

        foreach (var externalEffect in autoEvo.ExternalEffects)
        {
            if (externalEffect.Species != species)
                continue;

            // Ignore immediate effects, which are from the player as these don't want to be reported in teh GUI
            if (externalEffect.Immediate)
                continue;

            if (negativeOnly)
            {
                if (externalEffect.Constant > 0)
                    continue;
            }

            return true;
        }

        return false;
    }

    /// <summary>
    ///   Adds an external population effect to a species in the current patch
    /// </summary>
    /// <param name="species">Target species</param>
    /// <param name="constant">Change amount (constant part)</param>
    /// <param name="description">What caused the change</param>
    /// <param name="immediate">
    ///   If true, applied immediately. Should only be used for the player dying
    /// </param>
    /// <param name="coefficient">Change amount (coefficient part)</param>
    public void AlterSpeciesPopulationInCurrentPatch(Species species, int constant, string description,
        bool immediate = false, float coefficient = 1)
    {
        if (Map.CurrentPatch == null)
            throw new InvalidOperationException("No current patch set in map");

        AlterSpeciesPopulation(species, constant, description, Map.CurrentPatch, immediate, coefficient);
    }

    public void RemoveSpecies(Species species)
    {
        worldSpecies.Remove(species.ID);
    }

    public Species GetSpecies(uint id)
    {
        return worldSpecies[id];
    }

    public bool TryGetSpecies(uint id, [NotNullWhen(true)] out Species? species)
    {
        return worldSpecies.TryGetValue(id, out species);
    }

    /// <summary>
    ///   Finds the species that is the closest relative to the given species
    /// </summary>
    /// <param name="relatedTo">This is the species to which the closet relative is searched</param>
    /// <param name="onlyNonExtinct">If true, this method will only return non-extinct species</param>
    /// <param name="filter">Optional extra filter to discard results if this returns false</param>
    /// <returns>The closest related species or null</returns>
    public Species? GetClosestRelatedSpecies(Species relatedTo, bool onlyNonExtinct, Func<Species, bool>? filter)
    {
        // TODO: there is a rare bug here that this results in the "relatedTo" value being returned. This is worked
        // around in the continuation GUI shown to the player but other uses of this method if added in the future
        // could be impacted as well.

        // How closely related species are to the target
        var speciesDistance = new Dictionary<Species, int>();

        var relatedId = relatedTo.ID;

        int nextGeneration = 0;

        foreach (var generation in GenerationHistory)
        {
            if (nextGeneration != generation.Key)
            {
                GD.PrintErr(
                    $"World history is out of order, expected generation {nextGeneration} but got {generation.Key}");

                // Force the key to match, even if this causes gaps in the history
                if (generation.Key > nextGeneration)
                {
                    nextGeneration = generation.Key;
                    GD.PrintErr("Adjusted generation key to match");
                }
            }
            else
            {
                ++nextGeneration;
            }

            foreach (var recordSpecies in generation.Value.AllSpeciesData)
            {
                // Skip already handled species
                bool handled = false;

                foreach (var alreadyHandled in speciesDistance)
                {
                    if (alreadyHandled.Key.ID == recordSpecies.Key)
                    {
                        handled = true;
                        break;
                    }
                }

                if (handled)
                    continue;

                var currentRecordValue = recordSpecies.Value;

                // Directly split species
                if (currentRecordValue.MutatedPropertiesID == relatedId || currentRecordValue.SplitFromID == relatedId)
                {
                    // This cannot use historical species records as those record the historical populations and not
                    // current ones. And the Species objects wouldn't be in this world.
                    if (TryGetSpecies(recordSpecies.Key, out var candidateSpecies))
                    {
                        speciesDistance[candidateSpecies] = 1;
                    }
                }

                // Indirectly split species
                foreach (var existingDistance in speciesDistance)
                {
                    var existingId = existingDistance.Key.ID;

                    if (existingId != currentRecordValue.MutatedPropertiesID &&
                        existingId != currentRecordValue.SplitFromID)
                    {
                        continue;
                    }

                    if (TryGetSpecies(recordSpecies.Key, out var candidateSpecies))
                    {
                        // Distance is one more than the existing calculated distance that this current species is
                        // related to
                        speciesDistance[candidateSpecies] = existingDistance.Value + 1;
                    }

                    break;
                }
            }
        }

        // Find the best usable species with the minimum distance to the related species
        Species? result = null;
        int minDistance = int.MaxValue;
        int minGeneration = int.MaxValue;

        foreach (var entry in speciesDistance)
        {
            if (entry.Value > minDistance)
                continue;

            if ((onlyNonExtinct && entry.Key.IsExtinct) || entry.Key.Obsolete)
                continue;

            if (filter != null && !filter.Invoke(entry.Key))
                continue;

            // The entry also needs to be as little mutated compared to the player as possible (this is estimated based
            // on the generation of the species)
            if (minGeneration < entry.Key.Generation)
                continue;

            // If same as min distance population needs to be higher
            if (entry.Value == minDistance && result != null && entry.Key.Population <= result.Population)
                continue;

            minDistance = entry.Value;
            minGeneration = entry.Key.Generation;
            result = entry.Key;
        }

        return result;
    }

    /// <summary>
    ///   Moves a species to the multicellular stage
    /// </summary>
    /// <param name="species">
    ///   The species to convert to a multicellular one. No checks are done to make sure the species is
    ///   actually valid multicellular.
    /// </param>
    /// <param name="initialBlob">
    ///   If true, an initial blob of cells is created rather than just a single placed cell
    /// </param>
    public MulticellularSpecies ChangeSpeciesToMulticellular(Species species, bool initialBlob)
    {
        var microbeSpecies = (MicrobeSpecies)species;

        if (microbeSpecies.IsBacteria)
            throw new ArgumentException("bacteria can't turn multicellular");

        var workMemory1 = new List<Hex>();
        var workMemory2 = new List<Hex>();
        var workMemory3 = new HashSet<Hex>();

        var multicellularVersion = microbeSpecies.GenerateMulticellularVersion(initialBlob,
            workMemory1, workMemory2, workMemory3);

        multicellularVersion.OnEdited();
        SwitchSpecies(species, multicellularVersion);
        return multicellularVersion;
    }

    /// <summary>
    ///   Moves a species to the macroscopic stage
    /// </summary>
    /// <param name="species">
    ///   The species to convert to a macroscopic one. No checks are done to make sure the species is
    ///   actually valid multicellular.
    /// </param>
    public MacroscopicSpecies ChangeSpeciesToMacroscopic(Species species)
    {
        var earlySpecies = species as MulticellularSpecies;

        if (earlySpecies == null)
            throw new ArgumentException("Only multicellular species can become macroscopic species");

        var lateVersion = new MacroscopicSpecies(species.ID, species.Genus, species.Epithet);
        species.CopyDataToConvertedSpecies(lateVersion);

        // Copy all the cell types, even ones that are unused, so the player doesn't lose any when moving stages
        // in case they want to place them later
        lateVersion.ModifiableCellTypes.AddRange(earlySpecies.ModifiableCellTypes);

        // Create initial metaball layout from the cell layout
        // TODO: improve this algorithm

        // Create metaballs for everything first
        var metaballs = new List<MacroscopicMetaball>();

        foreach (var cellTemplate in earlySpecies.ModifiableGameplayCells)
        {
            var metaball = new MacroscopicMetaball(cellTemplate.ModifiableCellType)
            {
                Position = Hex.AxialToCartesian(cellTemplate.Position),
                Size = 1,
            };

            metaballs.Add(metaball);
        }

        // Then create the parent structure
        // Root is the closest metaball to the origin
        var rootMetaball = metaballs.OrderBy(m => m.Position.LengthSquared()).First();

        foreach (var metaball in metaballs)
        {
            if (ReferenceEquals(metaball, rootMetaball))
                continue;

            if (metaball.ModifiableParent != null)
                throw new Exception("Logic error in metaball initial parent calculation");

            // For now just pick the closest (and in case of ties, the closer to origin) metaball as the parent
            // Also avoid accidentally making short parent loops
            var potentialParents = metaballs
                .Where(m => !ReferenceEquals(m, metaball) && !ReferenceEquals(m.ModifiableParent, metaball))
                .OrderBy(m => m.Position.DistanceSquaredTo(metaball.Position)).ThenBy(m => m.Position.LengthSquared());

            bool foundSuitableParent = false;

            foreach (var parentCandidate in potentialParents)
            {
                // Prevent causing parent loops
                if (parentCandidate.HasAncestor(metaball))
                    continue;

                metaball.ModifiableParent = parentCandidate;
                foundSuitableParent = true;
                break;
            }

            if (!foundSuitableParent)
                throw new Exception("Could not find a suitable parent for metaball");
        }

        // Fix root to be at 0,0
        rootMetaball.Position = Vector3.Zero;

        // And finally move the metaballs to touch each other
        // Do this from the root down to not need to process metaballs multiple times
        // TODO: should this logic be in OnEdited for general use?

        var metaballsToPosition = new List<MacroscopicMetaball> { Capacity = metaballs.Count };

        // First build a good order to update the metaballs in
        foreach (var metaball in metaballs.OrderBy(m => m.Position.LengthSquared()))
        {
            RecursivelyAddBallsToList(metaballsToPosition, metaball);
        }

        // Next, calculate the direction vectors to parents
        var metaballParentVectors = new List<Vector3> { Capacity = metaballsToPosition.Count };

        foreach (var metaball in metaballsToPosition)
        {
            // Add dummy value for the root to not need to worry about that in the next loop
            metaballParentVectors.Add(metaball.DirectionToParent() ?? Vector3.Zero);
        }

        // And finally apply the positioning
        for (int i = 0; i < metaballsToPosition.Count; ++i)
        {
            var metaball = metaballsToPosition[i];

            // Don't position the root metaball here
            if (metaball.ModifiableParent == null)
                continue;

            metaball.AdjustPositionToTouchParent(metaballParentVectors[i]);
        }

        // Finish off by adding the metaballs to the layout in an order where all parents are added before the other
        // ones
        foreach (var metaball in metaballsToPosition)
            lateVersion.ModifiableBodyLayout.Add(metaball);

        lateVersion.ModifiableBodyLayout.VerifyMetaballsAreTouching();

        lateVersion.OnEdited();
        SwitchSpecies(species, lateVersion);
        return lateVersion;
    }

    /// <summary>
    ///   Should be called after a batch of species stage changes are done, for example after calling
    ///   <see cref="ChangeSpeciesToMulticellular"/>
    /// </summary>
    public void NotifySpeciesChangedStages()
    {
        if (autoEvo != null)
        {
            GD.Print("Canceling and restarting auto-evo to have stage changed species versions in it");
            ResetAutoEvoRun();
            IsAutoEvoFinished();
        }
    }

    /// <summary>
    ///   Stores a description of a global event into the game world records.
    /// </summary>
    /// <param name="description">The event's description</param>
    /// <param name="highlight">If true, the event will be highlighted in the timeline UI</param>
    /// <param name="showInReport">If true, the event will be shown on the report tab main page</param>
    /// <param name="iconPath">Resource path to the icon of the event</param>
    /// <param name="overrideTime">
    ///   If specified, overrides the time the event is for.
    ///   This can be used to generate events for the next / previous generations.
    /// </param>
    public void LogEvent(LocalizedString description, bool highlight = false,
        bool showInReport = false, string? iconPath = null, double overrideTime = -1)
    {
        if (eventsLog.Count > Constants.GLOBAL_EVENT_LOG_CAP)
        {
            var oldestKey = eventsLog.Keys.Min();
            eventsLog.Remove(oldestKey);
        }

        var time = overrideTime > 0 ? overrideTime : TotalPassedTime;

        if (!eventsLog.ContainsKey(time))
            eventsLog.Add(time, new List<GameEventDescription>());

        // Event already logged in timeline
        if (eventsLog[time].Any(e => e.Description.Equals(description)))
        {
            return;
        }

        eventsLog[time].Add(new GameEventDescription(description, iconPath, highlight, showInReport));
    }

    /// <summary>
    ///   Updates the light level in all patches according to <see cref="LightCycle"/> data.
    /// </summary>
    public void UpdateGlobalLightLevels()
    {
        foreach (var patch in Map.Patches.Values)
        {
            patch.UpdateCurrentSunlight(LightCycle.DayLightFraction);
        }
    }

    public void BuildEvolutionaryTree(EvolutionaryTree tree)
    {
        // Building the tree relies on the existence of a full history of generations stored in the current game. Since
        // we only started adding these in 0.6.0, it's impossible to build a tree in older saves.
        // TODO: avoid an ugly try/catch block by actually checking the original save version?
        if (GenerationHistory.Count < 1)
        {
            throw new InvalidOperationException("Generation history is empty");
        }

        tree.Clear();
        int nextGeneration = 0;

        foreach (var generation in GenerationHistory)
        {
            if (nextGeneration != generation.Key)
            {
                GD.PrintErr(
                    $"World history is out of order, expected generation {nextGeneration} but got {generation.Key}");

                // Force the key to match, even if this causes gaps in the history
                if (generation.Key > nextGeneration)
                {
                    nextGeneration = generation.Key;
                    GD.PrintErr("Adjusted generation key to match");
                }
            }
            else
            {
                ++nextGeneration;
            }

            var record = generation.Value;

            if (generation.Key == 0)
            {
                var initialSpecies = GenerationHistory[0].AllSpeciesData.Values.Select(s => s.Species).WhereNotNull();
                tree.Init(initialSpecies, PlayerSpecies.ID, PlayerSpecies.FormattedName);
                continue;
            }

            // Recover all omitted species data for this generation, so we can fill the tree
            var updatedSpeciesData = record.AllSpeciesData.ToDictionary(s => s.Key,
                s => GenerationRecord.GetFullSpeciesRecord(s.Key, generation.Key, GenerationHistory));

            tree.Update(updatedSpeciesData, generation.Key, record.TimeElapsed, PlayerSpecies.ID);
        }
    }

    /// <summary>
    ///   Returns the modifier that should be applied to events' compound production
    /// </summary>
    public float GetEventCompoundProductionCoefficient(Compound compound)
    {
        if (eventCompoundModifiers.TryGetValue(compound, out var coefficient))
            return coefficient;

        return 1.0f;
    }

    private void CreateRunIfMissing()
    {
        if (autoEvo != null)
            return;

        autoEvo = AutoEvo.AutoEvo.CreateRun(this, AutoEvoGlobalCache);
    }

    private uint GetNextSpeciesID()
    {
        var speciesId = ++speciesIdCounter;

        // Guard against running out of IDs
        if (speciesId == uint.MaxValue)
        {
            // TODO: implement species ID sequence reset (need to find unused ranges of species ID numbers for this
            // world
            throw new NotImplementedException(
                "World ran out of species ID numbers and restarting sequence is not implemented");
        }

        // Safety check against this code originating duplicate IDs
        if (worldSpecies.ContainsKey(speciesId))
            throw new InvalidOperationException($"New species ID is already registered in this world: {speciesId}");

#if DEBUG

        // Check the objects as well as dictionary keys in case a registered species' ID has changed
        foreach (var species in worldSpecies.Values)
        {
            if (species.ID == speciesId)
                throw new InvalidOperationException($"New species ID is already used in this world: {speciesId}");
        }
#endif

        return speciesId;
    }

    /// <summary>
    ///   Species made obsolete by the player switching species (on extinction) have all their populations removed so
    ///   they are not part of auto-evo results. This adds a zero population record for such species so that the
    ///   generation history (and the evolutionary tree) shows them as having gone extinct.
    /// </summary>
    /// <param name="records">The records of the new generation to add missing extinction records to</param>
    /// <param name="generation">The generation the records are for</param>
    private void AddExtinctionRecordsForObsoleteSpecies(Dictionary<uint, SpeciesRecordLite> records, int generation)
    {
        if (!GenerationHistory.TryGetValue(generation - 1, out var previousGeneration))
            return;

        foreach (var species in worldSpecies.Values)
        {
            if (!species.Obsolete || records.ContainsKey(species.ID))
                continue;

            // Only species that were still alive in the previous generation need to be marked as extinct now, this
            // also prevents adding a new extinction record each generation
            if (!previousGeneration.AllSpeciesData.TryGetValue(species.ID, out var previousRecord) ||
                previousRecord.Population <= 0)
            {
                continue;
            }

            records.Add(species.ID, new SpeciesRecordLite(0, null, null, null));
        }
    }

    private void SwitchSpecies(Species old, Species newSpecies)
    {
        GD.Print("Moving species ", old.FormattedIdentifier, " from ", old.GetType().Name, " to ",
            newSpecies.GetType().Name);

        RemoveSpecies(old);
        worldSpecies.Add(old.ID, newSpecies);

        if (newSpecies.ID != old.ID)
            GD.Print($"Species ID changed from {old.ID} to {newSpecies.ID} when replacing it");

        Map.ReplaceSpecies(old, newSpecies);

        if (PlayerSpecies == old)
            PlayerSpecies = newSpecies;
    }

    private void RecursivelyAddBallsToList(ICollection<MacroscopicMetaball> list, MacroscopicMetaball metaball)
    {
        if (list.Contains(metaball))
            return;

        if (metaball.ModifiableParent != null)
        {
            // Need to recursively add parents first to the list, this is absolutely required for the step where
            // these are added to the layout ultimately
            RecursivelyAddBallsToList(list, (MacroscopicMetaball)metaball.ModifiableParent);
        }

        list.Add(metaball);
    }

    private void ApplyCompoundLevelToEvents(Compound compound, WorldGenerationSettings.CompoundLevel level,
        WorldGenerationSettings.CompoundOptionsEffectOnEvents effect)
    {
        float modifier = level switch
        {
            WorldGenerationSettings.CompoundLevel.None => 0.0f,
            WorldGenerationSettings.CompoundLevel.VeryLow => 0.25f,
            WorldGenerationSettings.CompoundLevel.Low => 0.5f,
            WorldGenerationSettings.CompoundLevel.Average => 1.0f,
            WorldGenerationSettings.CompoundLevel.High => 1.5f,
            WorldGenerationSettings.CompoundLevel.VeryHigh => 3.0f,
            _ => throw new ArgumentOutOfRangeException($"Unexpected compound level option: {level}"),
        };

        modifier = 1.0f + (modifier - 1.0f) * effect switch
        {
            WorldGenerationSettings.CompoundOptionsEffectOnEvents.None => 0.0f,
            WorldGenerationSettings.CompoundOptionsEffectOnEvents.Medium => 0.5f,
            WorldGenerationSettings.CompoundOptionsEffectOnEvents.Full => 1.0f,
            _ => throw new ArgumentOutOfRangeException($"Unexpected compound level effect option: {effect}"),
        };

        eventCompoundModifiers.Add(compound, modifier);
    }
}
