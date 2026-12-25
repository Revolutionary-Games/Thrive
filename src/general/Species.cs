using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AutoEvo;
using Godot;
using SharedBase.Archive;

/// <summary>
///   Class that represents a species. This is an abstract base for
///   use by all stage-specific species classes.
/// </summary>
/// <remarks>
///   <para>
///     This must remain JSON serializable until fossil files are switched over to the archive system.
///   </para>
/// </remarks>
public abstract class Species : ICloneable, IArchivable, IReadOnlySpecies
{
    /// <summary>
    ///   This is not an auto property to make save compatibility easier
    /// </summary>
    private Dictionary<Compound, float>? cachedBaseReproductionCost;

    private Dictionary<Compound, float>? cachedTotalReproductionCost;

    protected Species(uint id, string genus, string epithet)
    {
        ID = id;
        Genus = genus;
        Epithet = epithet;
    }

    /// <summary>
    ///   This is the amount of each compound type cells of this type spawn with
    /// </summary>
    public Dictionary<Compound, float> InitialCompounds { get; private set; } = new();

    /// <summary>
    ///   The base compounds needed to reproduce an individual of this species. Do not modify the returned value.
    /// </summary>
    public IReadOnlyDictionary<Compound, float> BaseReproductionCost
    {
        get
        {
            if (cachedBaseReproductionCost != null)
                return cachedBaseReproductionCost;

            var result = new Dictionary<Compound, float>();
            CalculateBaseReproductionCost(result);
            cachedBaseReproductionCost = result;
            return result;
        }
    }

    /// <summary>
    ///   Unique id of this species, used to identify this
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     In the previous version a string name was used to identify species, but it was just the word species
    ///     followed by a sequential number, so now this is an actual number.
    ///   </para>
    /// </remarks>
    public uint ID { get; private set; }

    public string Genus { get; set; }
    public string Epithet { get; set; }

    /// <summary>
    ///   This is a special extra ID layer used in auto-evo to make caching instances work without keeping hundreds
    ///   of thousands of active species instances alive. Outside auto-evo this field should not be used. The values
    ///   will be quite random.
    /// </summary>
    public int AutoEvoAttemptCache { get; private set; }

    public Color SpeciesColour { get; set; } = new(1, 1, 1);

    /// <summary>
    ///   The colour value for GUI Components that want to show this species' colour.
    ///   This value has additional constraints compared to plain Colour,
    ///   for example, ensuring full opacity to avoid transparency, which can cause rendering bugs.
    /// </summary>
    public Color GUIColour
    {
        get
        {
            var colour = SpeciesColour;
            return new Color(colour.R, colour.G, colour.B, 1);
        }
    }

    /// <summary>
    ///   Set to true when this species has evolved to a different species class type. This is mostly used to detect
    ///   that old species that should no longer be in use, are not used. Once this has been set to true, don't set
    ///   this back to false.
    /// </summary>
    public bool Obsolete { get; set; }

    /// <summary>
    ///   This holds all behavioural values and defines how this species will behave in the environment.
    /// </summary>
    public IReadOnlyBehaviourDictionary Behaviour => ModifiableBehaviour;

    public BehaviourDictionary ModifiableBehaviour { get; set; } = new();

    /// <summary>
    ///   This is the global population (the sum of population in all patches)
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Changing this has no effect as this is set after auto-evo from the per-patch populations.
    ///   </para>
    /// </remarks>
    public long Population { get; set; } = 1;

    /// <summary>
    ///   The evolutionary generation of this species. Auto-evo advances it from the parent's generation when a mutation
    ///   or split takes effect, while the player advances it through the editor. Unchanged AI species do not advance
    ///   with each world history round, and ordinary clones preserve this value.
    /// </summary>
    public int Generation { get; set; } = 1;

    /// <summary>
    ///   When true, this is the player species
    /// </summary>
    public bool PlayerSpecies { get; private set; }

    /// <summary>
    ///   This is basically the "sex" of the species when played by the player.
    /// </summary>
    public GameteType PlayerGamete { get; set; } = GameteType.All;

    public EndosymbiosisData Endosymbiosis { get; private set; } = new();

    /// <summary>
    ///   Environmental tolerances of this species (determines what it can take in terms of habitat)
    /// </summary>
    public IReadOnlyEnvironmentalTolerances Tolerances => ModifiableTolerances;

    public EnvironmentalTolerances ModifiableTolerances { get; private set; } = new();

    public string FormattedName => Genus + " " + Epithet;

    public string ReadableName => FormattedName;

    /// <summary>
    ///   Returns <see cref="FormattedName"/> but includes bbcode tags for styling and hover-over tooltips. Player's
    ///   species will be emphasized with bolding.
    /// </summary>
    public string FormattedNameBbCode => PlayerSpecies ?
        $"[b][i]{FormattedNameBbCodeUnstyled}[/i][/b]" :
        $"[i]{FormattedNameBbCodeUnstyled}[/i]";

    /// <summary>
    ///   Returns <see cref="FormattedName"/> but includes bbcode tags for hover-over tooltips.
    /// </summary>
    public string FormattedNameBbCodeUnstyled => $"[url=species:{ID}]{FormattedName}[/url]";

    public string FormattedIdentifier => FormattedName + $" ({ID:n0})";

    /// <summary>
    ///   The main stage this species is in, for display purposes. This returns a game state as that is already
    ///   supported in translations, so we do it like this.
    /// </summary>
    public abstract Stage StageForDisplay { get; }

    public bool IsExtinct => Population <= 0;

    public abstract ushort CurrentArchiveVersion { get; }

    public abstract ArchiveObjectType ArchiveObjectType { get; }

    public bool CanBeReferencedInArchive => true;

    public static double ScalePopulationByType(Species speciesType, double rawPopulation)
    {
        // To not confuse the player that might see a 1 as the population but still seeing plenty of their species,
        // scale up the displayed numbers.
        if (speciesType is MicrobeSpecies or MulticellularSpecies)
        {
            // Scale is trillions to make it somewhat realistic for the entire oceans of microbes
            rawPopulation *= Constants.MICROBE_POPULATION_MULTIPLIER;
        }

        return rawPopulation;
    }

    public static void WriteToArchive(ISArchiveWriter writer, ArchiveObjectType type, object obj)
    {
        writer.WriteObject((Species)obj);
    }

    public static object ReadFromArchive(ISArchiveReader reader, Type knownType, ushort version, int referenceId)
    {
        // This forwards the reading to the correct version of the species
        if (typeof(MicrobeSpecies) == knownType)
            return MicrobeSpecies.ReadFromArchive(reader, version, referenceId);

        if (typeof(MulticellularSpecies) == knownType)
            return MulticellularSpecies.ReadFromArchive(reader, version, referenceId);

        throw new NotSupportedException($"Unknown species type for read forwarding: {knownType}");
    }

    public abstract void WriteToArchive(ISArchiveWriter writer);

    /// <summary>
    ///   Triggered when this species is changed somehow. Should update any data that is cached in the species
    ///   regarding its properties, including <see cref="RepositionToOrigin"/>
    /// </summary>
    public virtual void OnEdited()
    {
        // Do the light version operations that are in this auto-evo specific version
        OnAttemptedInAutoEvo(false);
    }

    /// <summary>
    ///   This is a lighter version of <see cref="OnEdited"/> that *must be* called before auto-evo does any score
    ///   calculation for a species. Otherwise, this will be used with outdated stats in pressure calculations.
    /// </summary>
    /// <param name="refreshCache">
    ///   True when a new cache ID is needed for auto-evo. Only call from auto-evo on initial generation
    ///   before any cache stats are done.
    /// </param>
    /// <param name="updateInitialCompounds">
    ///   False only for internal auto-evo candidates, to avoid expensive compound balance and storage
    ///   calculations for candidates discarded during selection. This improves performance and reduces
    ///   allocations. This clears their inherited initial compounds, which must be updated before inserting
    ///   them into the result miche tree, including candidates that will not pass the population check.
    /// </param>
    public virtual void OnAttemptedInAutoEvo(bool refreshCache, bool updateInitialCompounds = true)
    {
        cachedBaseReproductionCost = null;
        cachedTotalReproductionCost = null;

        if (!updateInitialCompounds)
            InitialCompounds.Clear();

        // We must skip regenerating the cache ID when not directly generated in auto-evo
        if (!refreshCache)
            return;

        AutoEvoAttemptCache = ModifyExistingSpecies.GetNextAutoEvoAttemptCacheNumber();

        // Avoid problems with 0
        if (AutoEvoAttemptCache == 0)
        {
            GD.Print("Auto-evo cache numbers have rolled around");
            AutoEvoAttemptCache = ModifyExistingSpecies.GetNextAutoEvoAttemptCacheNumber();
        }
    }

    /// <summary>
    ///   Repositions the structure of the species according to stage-specific rules
    /// </summary>
    /// <returns>True when repositioning happened, false if this was already positioned correctly</returns>
    public abstract bool RepositionToOrigin();

    public void SetPopulationFromPatches(long population)
    {
        if (population < 0)
        {
            Population = 0;
        }
        else
        {
            Population = population;
        }
    }

    /// <summary>
    ///   Immediate population change (from the player dying)
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     TODO: THIS ASSUMPTION IS NOW INVALID. WE MAY HAVE A BUG. AUTO-EVO SPECIES NUMBERS NOW NEED EXTRA CACHING
    ///     especially probably affects things if auto-evo is not set to run while playing.
    ///     This should be made sure to not affect auto-evo. As long
    ///     as auto-evo uses the per patch population numbers this
    ///     doesn't affect that.
    ///   </para>
    ///   <para>
    ///     In addition to this an external population effect needs to be sent to auto-evo,
    ///     otherwise this effect disappears when auto-evo finishes.
    ///   </para>
    /// </remarks>
    public void ApplyImmediatePopulationChange(long constant, float coefficient, Patch patch)
    {
        ThrowPopulationChangeErrorIfNotPlayer();

        var oldPopulation = patch.GetSpeciesGameplayPopulation(this);
        var population = (long)(oldPopulation * coefficient);
        population += constant;

        if (population < 0)
            population = 0;

        patch.UpdateSpeciesGameplayPopulation(this, population);
    }

    /// <summary>
    ///   Apply properties from the mutation that are mutable
    /// </summary>
    public virtual void ApplyMutation(Species mutation)
    {
#if DEBUG
        if (mutation.InitialCompounds.Count == 0)
        {
            throw new InvalidOperationException(
                $"Cannot apply mutation {mutation.FormattedIdentifier} without initial compounds");
        }
#endif

        InitialCompounds.Clear();

        foreach (var entry in mutation.InitialCompounds)
            InitialCompounds.Add(entry.Key, entry.Value);

        foreach (var entry in mutation.Behaviour)
            ModifiableBehaviour[entry.Key] = entry.Value;

        SpeciesColour = mutation.SpeciesColour;

        cachedBaseReproductionCost = null;

        // These don't mutate for a species
        // genus;
        // epithet;
        // endosymbiosis

        // And very important to not copy AutoEvoAttemptCache as that will mess up a future auto-evo run, potentially.
    }

    /// <summary>
    ///   Makes this the player species. This is a method as this is an important change
    /// </summary>
    public void BecomePlayerSpecies()
    {
        PlayerSpecies = true;
    }

    /// <summary>
    ///   Gets the size cost multiplier from the difficulty that applies to this species (player and AI species can
    ///   have different values)
    /// </summary>
    public float GetSizeCostMultiplier(WorldGenerationSettings worldSettings)
    {
        return worldSettings.GetSizeCostMultiplier(PlayerSpecies);
    }

    /// <summary>
    ///   Gets info specific to the species for storing into a new container class.
    ///   Used for patch snapshots, but could be expanded
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     TODO: Check overlap with ClonePropertiesTo
    ///   </para>
    /// </remarks>
    public SpeciesInfo RecordSpeciesInfo()
    {
        return new SpeciesInfo
        {
            ID = ID,
            Population = Population,
        };
    }

    /// <summary>
    ///   Only called by GameWorld when an externally created species is added to it. Should not be called from
    ///   anywhere else.
    /// </summary>
    /// <param name="newId">The new ID for this species for the new world</param>
    public void OnBecomePartOfWorld(uint newId)
    {
        ID = newId;
    }

    /// <summary>
    ///   Computes a set of initial compounds to spawn members of this species with based on what this species can
    ///   use
    /// </summary>
    public abstract void UpdateInitialCompounds();

    /// <summary>
    ///   Handles giving extra resources if spawned during the night (to prevent freshly spawned creatures not being
    ///   able to survive the night)
    /// </summary>
    /// <param name="targetStorage">Where to give the extra night-surviving compounds</param>
    /// <param name="spawnEnvironment">
    ///   The spawn environment the species member is in, derived classes may need more specific environments like
    ///   <see cref="IMicrobeSpawnEnvironment"/>.
    /// </param>
    public abstract void HandleNightSpawnCompounds(CompoundBag targetStorage, ISpawnEnvironmentInfo spawnEnvironment);

    /// <summary>
    ///   Updates the name of this species if the new name is valid
    /// </summary>
    /// <param name="newName">The new name to try to switch to</param>
    public void UpdateNameIfValid(string newName)
    {
        var match = Regex.Match(newName, Constants.SPECIES_NAME_REGEX, RegexOptions.None, TimeSpan.FromSeconds(1));
        if (match.Success)
        {
            Genus = match.Groups["genus"].Value;
            Epithet = match.Groups["epithet"].Value;

            GD.Print("Modified species name to: ", FormattedName);
        }
        else
        {
            GD.PrintErr("Invalid newName for species: ", newName);
        }
    }

    /// <summary>
    ///   Gets a species size factor used in parts of auto-evo
    /// </summary>
    /// <returns>Size factor of this species</returns>
    public abstract float GetPredationTargetSizeFactor();

    /// <summary>
    ///   Returns the cached total reproduction cost, calculating it on the first read after an edit.
    ///   The returned dictionary belongs to this species and must not be modified.
    /// </summary>
    /// <param name="workMemory">Exclusive temporary storage as in <see cref="CalculateTotalReproductionCost"/>.</param>
    public IReadOnlyDictionary<Compound, float> GetTotalReproductionCost(ref Dictionary<Compound, float>? workMemory)
    {
        if (cachedTotalReproductionCost != null)
            return cachedTotalReproductionCost;

        var result = new Dictionary<Compound, float>();
        CalculateTotalReproductionCost(result, ref workMemory);
        cachedTotalReproductionCost = result;
        return result;
    }

    /// <summary>
    ///   Replaces the contents of a caller-owned dictionary with the total reproduction cost, including organelles.
    ///   This does not read or update the cached costs.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     The two dictionaries must be distinct, exclusively owned by the caller and separate from the input data.
    ///     Do not reuse <paramref name="workMemory"/> until this method returns.
    ///   </para>
    /// </remarks>
    /// <param name="result">Receives the complete cost.</param>
    /// <param name="workMemory">Temporary storage allocated if needed. Its contents may be overwritten.</param>
    public virtual void CalculateTotalReproductionCost(Dictionary<Compound, float> result,
        ref Dictionary<Compound, float>? workMemory)
    {
        if (ReferenceEquals(result, workMemory))
            throw new ArgumentException("Result and work memory must be different dictionaries", nameof(workMemory));

        CalculateBaseReproductionCost(result);
    }

    /// <summary>
    ///   Creates a cloned version of the species. This should only
    ///   really be used if you need to modify a species while
    ///   referring to the old data. In, for example, the Mutations
    ///   code.
    /// </summary>
    /// <returns>Deep-cloned instance of this object</returns>
    public abstract object Clone();

    /// <summary>
    ///   Instead of overriding the GetHashCode method this is provided to make checking
    ///   "is this species visually the same as this other one" possible by comparing the hashes.
    /// </summary>
    /// <returns>The visual hash code</returns>
    public virtual ulong GetVisualHashCode()
    {
        // Name does not impact the visuals at all so do not use it here
        return SpeciesColour.GetVisualHashCode() * 67;
    }

    public virtual string GetDetailString()
    {
        // TODO: include endosymbiosis data?
        return Localization.Translate("SPECIES_DETAIL_TEXT").FormatSafe(FormattedNameBbCode,
            ID,
            Generation,
            Population,
            SpeciesColour.ToHtml(),
            string.Join("\n  ",
                Behaviour.Select(b => BehaviourDictionary.GetBehaviourLocalizedString(b.Key) + ": " + b.Value)));
    }

    public override string ToString()
    {
        return Obsolete ? "[OBSOLETE] " + FormattedIdentifier : FormattedIdentifier;
    }

    internal virtual void CopyDataToConvertedSpecies(Species species)
    {
        if (ID != species.ID)
            throw new ArgumentException("ID must be same in the target species (it needs to be a duplicated species)");

        foreach (var entry in Behaviour)
            species.ModifiableBehaviour[entry.Key] = entry.Value;

        // Genus and epithet aren't copied as they are required constructor parameters
        species.SpeciesColour = SpeciesColour;
        species.Population = Population;
        species.Generation = Generation;
        species.PlayerSpecies = PlayerSpecies;

        // Preserve an endosymbiosis progress object as the same, as this is meant to be used when converting species
        // types
        species.Endosymbiosis = Endosymbiosis;

        // Preserve configured tolerances to not lose them when converting species types
        species.ModifiableTolerances.CopyFrom(Tolerances);
    }

    /// <summary>
    ///   Helper for child classes to implement Clone
    /// </summary>
    internal void ClonePropertiesTo(Species species)
    {
        foreach (var entry in InitialCompounds)
            species.InitialCompounds[entry.Key] = entry.Value;

        foreach (var entry in Behaviour)
            species.ModifiableBehaviour[entry.Key] = entry.Value;

        species.Endosymbiosis = Endosymbiosis.Clone();
        species.ModifiableTolerances = ModifiableTolerances.Clone();

        // Genus and epithet aren't copied as they are required constructor parameters
        species.SpeciesColour = SpeciesColour;
        species.Population = Population;
        species.Generation = Generation;
        species.ID = ID;

        // There can only be one player species at a time, so to avoid adding a method to reset this flag when
        // mutating, this property is just not copied
        // species.PlayerSpecies = PlayerSpecies;
    }

    protected virtual void WriteBasePropertiesToArchive(ISArchiveWriter writer)
    {
        writer.Write(ID);
        writer.Write(Genus);
        writer.Write(Epithet);

        writer.WriteObject(InitialCompounds);
        writer.Write(SpeciesColour);
        writer.Write(Obsolete);
        writer.WriteObject((IArchivable)ModifiableBehaviour);
        writer.Write(Population);
        writer.Write(Generation);
        writer.Write(PlayerSpecies);

        writer.WriteObjectProperties(Endosymbiosis);
        writer.WriteObjectProperties(ModifiableTolerances);
    }

    protected virtual void ReadNonConstructorBaseProperties(ISArchiveReader reader, ushort version)
    {
        if (version != 1)
            throw new InvalidArchiveVersionException(version, 1);

        InitialCompounds = reader.ReadObject<Dictionary<Compound, float>>();
        SpeciesColour = reader.ReadColor();
        Obsolete = reader.ReadBool();
        ModifiableBehaviour = reader.ReadObject<BehaviourDictionary>();
        Population = reader.ReadInt64();
        Generation = reader.ReadInt32();
        PlayerSpecies = reader.ReadBool();
        reader.ReadObjectProperties(Endosymbiosis);
        reader.ReadObjectProperties(ModifiableTolerances);
    }

    /// <summary>
    ///   Replaces the contents of <paramref name="result"/> with the base reproduction cost only.
    ///   This method does not calculate organelle costs or other additional costs.
    /// </summary>
    protected virtual void CalculateBaseReproductionCost(Dictionary<Compound, float> result)
    {
        result.Clear();

        if (Constants.MICROBE_REPRODUCTION_COST_BASE_AMMONIA > 0)
        {
            result.Add(Compound.Ammonia,
                Constants.MICROBE_REPRODUCTION_COST_BASE_AMMONIA);
        }

        if (Constants.MICROBE_REPRODUCTION_COST_BASE_PHOSPHATES > 0)
        {
            result.Add(Compound.Phosphates, Constants.MICROBE_REPRODUCTION_COST_BASE_PHOSPHATES);
        }
    }

    private void ThrowPopulationChangeErrorIfNotPlayer()
    {
        if (!PlayerSpecies)
            throw new InvalidOperationException("Cannot apply an immediate population change to an AI species");
    }
}
