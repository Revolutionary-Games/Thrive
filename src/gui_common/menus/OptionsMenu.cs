using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Tutorial;

/// <summary>
///   Handles the logic for the options-menu GUI.
/// </summary>
/// <remarks>
///   <para>
///     As this is a very large file, please pay close attention to ordering and grouping of variables and methods to
///     match the tab and order they exist in the scene.
///   </para>
/// </remarks>
public partial class OptionsMenu : ControlWithInput
{
    /// <summary>
    ///   Sliders aren't disabled by default (or at least the ones most recently added) when the relevant option is
    ///   disabled as navigation focus isn't super clear in those cases due to:
    ///   TODO: https://github.com/Revolutionary-Games/Thrive/issues/4010
    /// </summary>
    [Export]
    public bool DisableInactiveSliders;

    [Export]
    public float MaxRenderScale = 1.05f;

    [Export]
    public float MinRenderScale = 0.60f;

    [Export]
    public float RenderScaleStep = 0.025f;

    private static readonly Lazy<List<string>> LanguagesCache = new(() =>
        TranslationServer.GetLoadedLocales().OrderBy(i => i, StringComparer.InvariantCulture).ToList());

    // TODO: this should be refreshed periodically to support user plugging in new devices
    private static readonly List<string> AudioOutputDevicesCache = AudioServer
        .GetOutputDeviceList().Where(d => d != Constants.DEFAULT_AUDIO_OUTPUT_DEVICE_NAME)
        .Prepend(Constants.DEFAULT_AUDIO_OUTPUT_DEVICE_NAME).ToList();

    private readonly List<DisplayInfo> displaysCache = new();

#pragma warning disable CA2213

    [Export]
    private Button backButton = null!;

    [Export]
    private Button resetButton = null!;

    [Export]
    private Button saveButton = null!;

    // Tab selector buttons
    [Export]
    private TabButtons tabButtons = null!;

    [Export]
    private Button graphicsButton = null!;

    [Export]
    private Button soundButton = null!;

    [Export]
    private Button performanceButton = null!;

    [Export]
    private Button inputsButton = null!;

    [Export]
    private Button miscButton = null!;

    // Graphics tab
    [Export]
    private Control graphicsTab = null!;

    [Export]
    private CheckButton vsync = null!;

    [Export]
    private OptionButton graphicsPreset = null!;

    [Export]
    private VBoxContainer displayOptionContainer = null!;

    [Export]
    private OptionButton display = null!;

    [Export]
    private Label? resolution;

    [Export]
    private OptionButton displayMode = null!;

    [Export]
    private OptionButton antiAliasingMode = null!;

    [Export]
    private Control msaaSection = null!;

    [Export]
    private OptionButton msaaResolution = null!;

    [Export]
    private Slider renderScale = null!;

    [Export]
    private Label renderScaleLabel = null!;

    [Export]
    private OptionButton upscalingMethod = null!;

    [Export]
    private Slider upscalingSharpening = null!;

    [Export]
    private OptionButton maxFramesPerSecond = null!;

    [Export]
    private OptionButton colourblindSetting = null!;

    [Export]
    private OptionButton shaderQualitySetting = null!;

    [Export]
    private OptionButton shadowResolutionSetting = null!;

    [Export]
    private OptionButton shadowFilteringQualitySetting = null!;

    [Export]
    private CheckButton chromaticAberrationToggle = null!;

    [Export]
    private Slider chromaticAberrationSlider = null!;

    [Export]
    private OptionButton controllerPromptType = null!;

    [Export]
    private CheckButton displayAbilitiesHotBarToggle = null!;

    [Export]
    private OptionButton anisotropicFilterLevel = null!;

    [Export]
    private Label currentGUIScaleDisplay = null!;

    [Export]
    private CheckButton damageEffect = null!;

    [Export]
    private OptionButton strainVisibility = null!;

    [Export]
    private CheckButton displayBackgroundParticlesToggle = null!;

    [Export]
    private CheckButton guiLightEffectsToggle = null!;

    [Export]
    private CheckButton displayPartNamesToggle = null!;

    [Export]
    private CheckButton displayMenu3DBackgroundsToggle = null!;

    [Export]
    private CheckButton displayMicrobeBackgroundDistortionToggle = null!;

    [Export]
    private CheckButton lowQualityBackgroundBlurToggle = null!;

    [Export]
    private OptionButton microbeCurrentParticles = null!;

    [Export]
    private CheckButton bloomEffectToggle = null!;

    [Export]
    private Slider bloomSlider = null!;

    [Export]
    private Slider blurSlider = null!;

    [Export]
    private Label gpuName = null!;

    [Export]
    private Label usedRendererName = null!;

    [Export]
    private Label videoMemory = null!;

    // Sound tab
    [Export]
    private Control soundTab = null!;

    [Export]
    private Slider masterVolume = null!;

    [Export]
    private CheckBox masterMuted = null!;

    [Export]
    private Slider musicVolume = null!;

    [Export]
    private CheckBox musicMuted = null!;

    [Export]
    private Slider ambianceVolume = null!;

    [Export]
    private CheckBox ambianceMuted = null!;

    [Export]
    private Slider sfxVolume = null!;

    [Export]
    private CheckBox sfxMuted = null!;

    [Export]
    private Slider guiVolume = null!;

    [Export]
    private CheckBox guiMuted = null!;

    [Export]
    private OptionButton audioOutputDeviceSelection = null!;

    [Export]
    private OptionButton languageSelection = null!;

    [Export]
    private Button resetLanguageButton = null!;

    [Export]
    private Label languageProgressLabel = null!;

    // Performance tab
    [Export]
    private Control performanceTab = null!;

    [Export]
    private OptionButton cloudInterval = null!;

    [Export]
    private VBoxContainer cloudResolutionTitle = null!;

    [Export]
    private OptionButton cloudResolution = null!;

    [Export]
    private HSlider alternativeTimescaleSlider = null!;

    [Export]
    private Label alternativeTimescaleLabel = null!;

    [Export]
    private CheckButton runAutoEvoDuringGameplay = null!;

    [Export]
    private CheckButton runGameSimulationMultithreaded = null!;

    [Export]
    private Label detectedCPUCount = null!;

    [Export]
    private Label activeThreadCount = null!;

    [Export]
    private CheckButton assumeHyperthreading = null!;

    [Export]
    private CheckButton useManualThreadCount = null!;

    [Export]
    private Slider threadCountSlider = null!;

    [Export]
    private CheckButton useManualNativeThreadCount = null!;

    [Export]
    private Slider nativeThreadCountSlider = null!;

    [Export]
    private OptionButton maxSpawnedEntities = null!;

    [Export]
    private CheckButton useDiskCaching = null!;

    [Export]
    private Slider maxCacheSizeSlider = null!;

    [Export]
    private Label maxCacheSizeLabel = null!;

    [Export]
    private Label currentCacheSize = null!;

    // Advanced cache settings
    [Export]
    private Slider maxMemoryCacheTimeSlider = null!;

    [Export]
    private Label maxMemoryCacheTimeLabel = null!;

    [Export]
    private Slider maxDiskCacheTimeSlider = null!;

    [Export]
    private Label maxDiskCacheTimeLabel = null!;

    [Export]
    private Slider maxMemoryItemsSlider = null!;

    [Export]
    private Label maxMemoryItemsLabel = null!;

    [Export]
    private Slider maxMemoryOnlyCacheTimeSlider = null!;

    [Export]
    private Label maxMemoryOnlyCacheTimeLabel = null!;

    // Inputs tab
    [Export]
    private Control inputsTab = null!;

    [Export]
    private CheckButton mouseAxisSensitivitiesBound = null!;

    [Export]
    private Slider mouseHorizontalSensitivity = null!;

    [Export]
    private Button mouseHorizontalInverted = null!;

    [Export]
    private Slider mouseVerticalSensitivity = null!;

    [Export]
    private Button mouseVerticalInverted = null!;

    [Export]
    private OptionButton mouseWindowSizeScaling = null!;

    [Export]
    private CheckButton mouseWindowSizeScalingWithLogicalSize = null!;

    [Export]
    private CheckButton controllerAxisSensitivitiesBound = null!;

    [Export]
    private Slider controllerHorizontalSensitivity = null!;

    [Export]
    private Button controllerHorizontalInverted = null!;

    [Export]
    private Slider controllerVerticalSensitivity = null!;

    [Export]
    private Button controllerVerticalInverted = null!;

    [Export]
    private OptionButton twoDimensionalMovement = null!;

    [Export]
    private OptionButton threeDimensionalMovement = null!;

    [Export]
    private CheckButton mouseEdgePanEnabled = null!;

    [Export]
    private Slider mouseEdgePanSensitivity = null!;

    [Export]
    private InputBindingEditor inputBindingEditor = null!;

    [Export]
    private ControllerDeadzoneConfiguration deadzoneConfigurationPopup = null!;

    // Misc tab
    [Export]
    private Control miscTab = null!;

    [Export]
    private CheckButton playIntro = null!;

    [Export]
    private CheckButton playMicrobeIntro = null!;

    [Export]
    private CheckButton cheats = null!;

    [Export]
    private CheckButton tutorialsEnabledOnNewGame = null!;

    [Export]
    private CheckButton autoSave = null!;

    [Export]
    private SpinBox maxAutoSaves = null!;

    [Export]
    private SpinBox maxQuickSaves = null!;

    [Export]
    private CheckButton customUsernameEnabled = null!;

    [Export]
    private LineEdit customUsername = null!;

    [Export]
    private CheckButton webFeedsEnabled = null!;

    [Export]
    private CheckButton microbeRippleEffect = null!;

    [Export]
    private CheckButton microbeCameraTilt = null!;

    [Export]
    private CheckButton showNewPatchNotes = null!;

    [Export]
    private Label dismissedNoticeCount = null!;

    [Export]
    private OptionButton screenEffectSelect = null!;

    [Export]
    private Label commitLabel = null!;

    [Export]
    private Label builtAtLabel = null!;

    [Export]
    private CheckButton tutorialsEnabled = null!;

    [Export]
    private VBoxContainer tutorialsEnabledContainer = null!;

    [Export]
    private CheckButton unsavedProgressWarningEnabled = null!;

    [Export]
    private Button resetAchievementsButton = null!;

    // Confirmation Boxes
    [Export]
    private CustomConfirmationDialog screenshotDirectoryWarningBox = null!;

    [Export]
    private CustomWindow backConfirmationBox = null!;

    [Export]
    private CustomConfirmationDialog defaultsConfirmationBox = null!;

    [Export]
    private CustomConfirmationDialog confirmAchievementsReset = null!;

    [Export]
    private ErrorDialog errorAcceptBox = null!;

    [Export]
    private CustomWindow patchNotesBox = null!;

    [Export]
    private PatchNotesDisplayer patchNotesDisplayer = null!;
#pragma warning restore CA2213

    // Misc

    private OptionsMode optionsMode;
    private OptionsTab selectedOptionsTab;

    /// <summary>
    ///   Copy of the settings object that should match what is saved to the configuration file,
    ///   used for comparing and restoring to the previous state.
    /// </summary>
    private Settings savedSettings = null!;

    private bool savedTutorialsEnabled;

    private GameProperties? gameProperties;

    private bool elementItemSelectionsInitialized;

    private double displayedCacheSize = -1;

    private bool isProgrammaticControlUpdateInProgress;

    // Signals

    [Signal]
    public delegate void OnOptionsClosedEventHandler();

    public enum OptionsMode
    {
        MainMenu,
        InGame,
    }

    public enum OptionsTab
    {
        Graphics,
        Sound,
        Performance,
        Inputs,
        Miscellaneous,
    }

    private static List<string> Languages => LanguagesCache.Value;
    private static List<string> AudioOutputDevices => AudioOutputDevicesCache;

    public override void _Ready()
    {
        if (IsVisibleInTree())
        {
            GD.Print("Immediately loading options menu items as it is visible in _Ready");
            InitializeOptionsSelections();
        }

        deadzoneConfigurationPopup.OnDeadzonesConfirmed += OnDeadzoneConfigurationChanged;

        GetViewport().Connect(Viewport.SignalName.SizeChanged, new Callable(this, nameof(DisplayResolution)));

        selectedOptionsTab = OptionsTab.Graphics;

        // For now, only show this very crazy button in debug mode
#if DEBUG
        resetAchievementsButton.Visible = true;
#endif
    }

    public override void _EnterTree()
    {
        base._EnterTree();

        cloudResolutionTitle.RegisterToolTipForControl("cloudResolution", "options", false);
        guiLightEffectsToggle.RegisterToolTipForControl("guiLightEffects", "options", false);
        assumeHyperthreading.RegisterToolTipForControl("assumeHyperthreading", "options", false);
        unsavedProgressWarningEnabled.RegisterToolTipForControl("unsavedProgressWarning", "options", false);
        displayOptionContainer.Visible = !FeatureInformation.IsMobile;

        Localization.Instance.OnTranslationsChanged += OnTranslationsChanged;
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        Localization.Instance.OnTranslationsChanged -= OnTranslationsChanged;

        cloudResolutionTitle.UnRegisterToolTipForControl("cloudResolution", "options");
        guiLightEffectsToggle.UnRegisterToolTipForControl("guiLightEffects", "options");
        assumeHyperthreading.UnRegisterToolTipForControl("assumeHyperthreading", "options");
        unsavedProgressWarningEnabled.UnRegisterToolTipForControl("unsavedProgressWarning", "options");
    }

    /// <summary>
    ///   A few checks need to re-run periodically so this does that. This uses physics process purely to run less
    ///   often than on each frame.
    /// </summary>
    public override void _PhysicsProcess(double delta)
    {
        base._PhysicsProcess(delta);

        UpdateCurrentCacheSize();
    }

    /// <summary>
    ///   Opens the options menu with main menu configuration settings.
    /// </summary>
    public void OpenFromMainMenu()
    {
        // Shouldn't do anything if options is already open.
        if (Visible)
            return;

        InitializeOptionsSelections();

        // Copy the live game settings so we can check against them for changes.
        savedSettings = Settings.Instance.Clone();

        // Set the mode to the one we opened with and disable any options that should only be visible in-game.
        SwitchMode(OptionsMode.MainMenu);

        // Set the state of the gui controls to match the settings.
        ApplySettingsToControls(savedSettings);
        UpdateResetSaveButtonState();

        // Calculate and set the minimum size of the tab buttons
        tabButtons.SetCustomMinimumSize();

        Show();
    }

    /// <summary>
    ///   Opens the options menu with in game settings.
    /// </summary>
    public void OpenFromInGame(GameProperties gameProperties)
    {
        // Shouldn't do anything if the menu is already open.
        if (Visible)
            return;

        InitializeOptionsSelections();

        // Copy the live game settings so we can check against them for changes.
        savedSettings = Settings.Instance.Clone();
        savedTutorialsEnabled = gameProperties.TutorialState.Enabled;

        // Need a reference to game properties in the current game for later comparisons.
        this.gameProperties = gameProperties;

        // Set the mode to the one we opened with and show/hide any options that should only be visible
        // when the options menu is opened from in-game.
        SwitchMode(OptionsMode.InGame);

        // Set the state of the gui controls to match the settings.
        isProgrammaticControlUpdateInProgress = true;
        tutorialsEnabled.ButtonPressed = savedTutorialsEnabled;
        ApplySettingsToControlsInternal(savedSettings);
        isProgrammaticControlUpdateInProgress = false;

        UpdateResetSaveButtonState();

        // Calculate and set the minimum size of the tab buttons
        tabButtons.SetCustomMinimumSize();

        Show();
    }

    /// <summary>
    ///   Applies the values of a settings object to all corresponding options menu GUI controls.
    /// </summary>
    public void ApplySettingsToControls(Settings settings)
    {
        isProgrammaticControlUpdateInProgress = true;
        ApplySettingsToControlsInternal(settings);
        isProgrammaticControlUpdateInProgress = false;
    }

    public void ApplyGraphicsPresetOptionsToControls(Settings settings)
    {
        isProgrammaticControlUpdateInProgress = true;
        ApplyGraphicsPresetOptionsToControlsInternal(settings);
        isProgrammaticControlUpdateInProgress = false;
    }

    [RunOnKeyDown("ui_cancel", Priority = Constants.SUBMENU_CANCEL_PRIORITY, RunWhilePaused = true)]
    public bool OnEscapePressed()
    {
        // Only handle keypress when visible
        if (!Visible)
            return false;

        if (!Exit())
        {
            // We are prevented from exiting, consume this input
            return true;
        }

        // If it is opened from InGame then let the pause menu hide too.
        if (optionsMode == OptionsMode.InGame)
        {
            return false;
        }

        return true;
    }

    public void SelectOptionsTab(OptionsTab tab)
    {
        ChangeSettingsTab(tab.ToString());
    }

    private void InitializeOptionsSelections()
    {
        if (elementItemSelectionsInitialized)
            return;

        elementItemSelectionsInitialized = true;

        RefreshDisplayCache();
        DisplayDisplayList();
        LoadLanguages();
        LoadAudioOutputDevices();
        LoadScreenEffects();
    }

    private void ApplySettingsToControlsInternal(Settings settings)
    {
        var simulationParameters = SimulationParameters.Instance;

        // Graphics
        vsync.ButtonPressed = settings.VSync;
        graphicsPreset.Selected = CalculateGraphicsPreset(settings);
        ApplyGraphicsPresetOptionsToControlsInternal(settings);
        displayMode.Selected = DisplayModeToIndex(settings.DisplayMode);
        maxFramesPerSecond.Selected = MaxFPSValueToIndex(settings.MaxFramesPerSecond);
        upscalingSharpening.Value = settings.UpscalingSharpening;
        colourblindSetting.Selected = settings.ColourblindSetting;
        chromaticAberrationSlider.Value = settings.ChromaticAmount;
        chromaticAberrationSlider.Editable = settings.ChromaticEnabled || !DisableInactiveSliders;
        controllerPromptType.Selected = ControllerPromptTypeToIndex(settings.ControllerPromptType);
        displayAbilitiesHotBarToggle.ButtonPressed = settings.DisplayAbilitiesHotBar;
        damageEffect.ButtonPressed = settings.ScreenDamageEffect;
        strainVisibility.Selected = (int)settings.StrainBarVisibilityMode.Value;
        microbeCameraTilt.ButtonPressed = settings.MicrobeCameraTilt;
        displayPartNamesToggle.ButtonPressed = settings.DisplayPartNames;
        bloomSlider.Value = settings.BloomStrength;
        bloomSlider.Editable = settings.BloomEnabled || !DisableInactiveSliders;
        DisplayResolution();
        DisplayGpuInfo();
        UpdateDisplay();

        // Sound
        masterVolume.Value = ConvertDbToSoundBar(settings.VolumeMaster);
        masterMuted.ButtonPressed = settings.VolumeMasterMuted;
        musicVolume.Value = ConvertDbToSoundBar(settings.VolumeMusic);
        musicMuted.ButtonPressed = settings.VolumeMusicMuted;
        ambianceVolume.Value = ConvertDbToSoundBar(settings.VolumeAmbiance);
        ambianceMuted.ButtonPressed = settings.VolumeAmbianceMuted;
        sfxVolume.Value = ConvertDbToSoundBar(settings.VolumeSFX);
        sfxMuted.ButtonPressed = settings.VolumeSFXMuted;
        guiVolume.Value = ConvertDbToSoundBar(settings.VolumeGUI);
        guiMuted.ButtonPressed = settings.VolumeGUIMuted;
        UpdateSelectedLanguage(settings);
        UpdateSelectedAudioOutputDevice(settings);

        // Hide or show the reset language button based on the selected language
        resetLanguageButton.Visible = settings.SelectedLanguage.Value != null &&
            settings.SelectedLanguage.Value != Settings.DefaultLanguage;
        UpdateCurrentLanguageProgress();

        // Performance
        cloudInterval.Selected = CloudIntervalToIndex(settings.CloudUpdateInterval);
        cloudResolution.Selected = CloudResolutionToIndex(settings.CloudResolution);
        alternativeTimescaleSlider.Value = settings.AlternativeTimescale;
        runAutoEvoDuringGameplay.ButtonPressed = settings.RunAutoEvoDuringGamePlay;
        runGameSimulationMultithreaded.ButtonPressed = settings.RunGameSimulationMultithreaded;
        assumeHyperthreading.ButtonPressed = settings.AssumeCPUHasHyperthreading;
        useManualThreadCount.ButtonPressed = settings.UseManualThreadCount;
        threadCountSlider.Value = settings.ThreadCount;
        threadCountSlider.Editable = settings.UseManualThreadCount;
        useManualNativeThreadCount.ButtonPressed = settings.UseManualNativeThreadCount;
        nativeThreadCountSlider.Value = settings.NativeThreadCount;
        nativeThreadCountSlider.Editable = settings.UseManualNativeThreadCount;
        maxSpawnedEntities.Selected = MaxEntitiesValueToIndex(settings.MaxSpawnedEntities);
        useDiskCaching.ButtonPressed = settings.UseDiskCache;
        maxCacheSizeSlider.Value = settings.DiskCacheSize;
        maxMemoryCacheTimeSlider.Value = settings.DiskMemoryCachePortionTime;
        maxDiskCacheTimeSlider.Value = settings.DiskCacheMaxTime;
        maxMemoryItemsSlider.Value = settings.MemoryCacheMaxSize;
        maxMemoryOnlyCacheTimeSlider.Value = settings.MemoryOnlyCacheTime;

        UpdateAlternativeTimescale();
        UpdateDetectedCPUCount();
        UpdateMaxCacheSize();
        UpdateMaxDiskCacheItemTime();
        UpdateMaxMemoryItems();
        UpdateDiskMemoryPortionCacheTime();
        UpdateMemoryOnlyCacheTime();
        ApplyCacheSliderEnabledStates();
        UpdateGUIScale(settings);

        UpdateCurrentCacheSize();

        // Input
        mouseAxisSensitivitiesBound.ButtonPressed =
            settings.HorizontalMouseLookSensitivity.Equals(settings.VerticalMouseLookSensitivity);
        mouseHorizontalSensitivity.Value = MouseInputSensitivityToBarValue(settings.HorizontalMouseLookSensitivity);
        mouseHorizontalInverted.ButtonPressed = settings.InvertHorizontalMouseLook;
        mouseVerticalSensitivity.Editable = !mouseAxisSensitivitiesBound.ButtonPressed;
        mouseVerticalSensitivity.FocusMode =
            mouseAxisSensitivitiesBound.ButtonPressed ? FocusModeEnum.Click : FocusModeEnum.All;
        mouseVerticalSensitivity.Value = MouseInputSensitivityToBarValue(settings.VerticalMouseLookSensitivity);
        mouseVerticalInverted.ButtonPressed = settings.InvertVerticalMouseLook;
        mouseWindowSizeScaling.Selected = MouseInputScalingToIndex(settings.ScaleMouseInputByWindowSize);
        mouseWindowSizeScalingWithLogicalSize.ButtonPressed = settings.InputWindowSizeIsLogicalSize;

        controllerAxisSensitivitiesBound.ButtonPressed =
            settings.HorizontalControllerLookSensitivity.Equals(settings.VerticalControllerLookSensitivity);
        controllerHorizontalSensitivity.Value =
            ControllerInputSensitivityToBarValue(settings.HorizontalControllerLookSensitivity);
        controllerHorizontalInverted.ButtonPressed = settings.InvertHorizontalControllerLook;
        controllerVerticalSensitivity.Editable = !controllerAxisSensitivitiesBound.ButtonPressed;
        controllerVerticalSensitivity.Value =
            ControllerInputSensitivityToBarValue(settings.VerticalControllerLookSensitivity);
        controllerVerticalInverted.ButtonPressed = settings.InvertVerticalControllerLook;

        twoDimensionalMovement.Selected = Movement2DToIndex(settings.TwoDimensionalMovement);
        threeDimensionalMovement.Selected = Movement3DToIndex(settings.ThreeDimensionalMovement);

        mouseEdgePanEnabled.ButtonPressed = settings.PanStrategyViewWithMouse;
        mouseEdgePanSensitivity.Value = settings.PanStrategyViewMouseSpeed;
        mouseEdgePanSensitivity.Editable = mouseEdgePanEnabled.ButtonPressed;
        mouseEdgePanSensitivity.FocusMode = mouseEdgePanEnabled.ButtonPressed ? FocusModeEnum.All : FocusModeEnum.Click;

        BuildInputRebindControls();

        // Misc
        playIntro.ButtonPressed = settings.PlayIntroVideo;
        playMicrobeIntro.ButtonPressed = settings.PlayMicrobeIntroVideo;
        tutorialsEnabledOnNewGame.ButtonPressed = settings.TutorialsEnabled;
        cheats.ButtonPressed = settings.CheatsEnabled;
        autoSave.ButtonPressed = settings.AutoSaveEnabled;
        maxAutoSaves.Value = settings.MaxAutoSaves;
        maxAutoSaves.Editable = settings.AutoSaveEnabled;
        maxQuickSaves.Value = settings.MaxQuickSaves;
        customUsernameEnabled.ButtonPressed = settings.CustomUsernameEnabled;
        customUsername.Text = settings.CustomUsername.Value != null ?
            settings.CustomUsername :
            Settings.EnvironmentUserName;
        customUsername.Editable = settings.CustomUsernameEnabled;
        webFeedsEnabled.ButtonPressed = settings.ThriveNewsFeedEnabled;
        showNewPatchNotes.ButtonPressed = settings.ShowNewPatchNotes;
        screenEffectSelect.Selected = settings.CurrentScreenEffect.Value != null ?
            settings.CurrentScreenEffect.Value.Index :
            simulationParameters.GetScreenEffectByIndex(0).Index;
        unsavedProgressWarningEnabled.ButtonPressed = settings.ShowUnsavedProgressWarning;

        UpdateDismissedNoticeCount();
        UpdateShownCommit();

        // Lock out some graphics settings based on the used renderer
        if (FeatureInformation.GetVideoDriver() == FeatureInformation.VideoDriver.Opengl3)
        {
            upscalingMethod.Disabled = true;
            upscalingSharpening.Editable = false;
        }
        else
        {
            upscalingMethod.Disabled = false;
        }
    }

    private void ApplyGraphicsPresetOptionsToControlsInternal(Settings settings)
    {
        // This list of stuff to update must match the GraphicsPresets class
        antiAliasingMode.Selected = AntiAliasingModeToIndex(settings.AntiAliasing);
        msaaResolution.Selected = MSAAResolutionToIndex(settings.MSAAResolution);
        anisotropicFilterLevel.Selected = AnisotropicFilterLevelToIndex(settings.AnisotropicFilterLevel);
        renderScale.Value = settings.RenderScale;
        upscalingMethod.Selected = UpscalingMethodValueToIndex(settings.UpscalingMethod);
        upscalingSharpening.Editable = settings.UpscalingMethod.Value != Settings.UpscalingMode.Bilinear;
        shaderQualitySetting.Selected = ShaderQualityValueToIndex(settings.ShaderQuality);
        shadowResolutionSetting.Selected = ShadowResolutionValueToIndex(settings.ShadowResolution.Value);
        shadowFilteringQualitySetting.Selected = ShadowFilteringValueToIndex(settings.ShadowFilteringQuality.Value);
        chromaticAberrationToggle.ButtonPressed = settings.ChromaticEnabled;
        chromaticAberrationSlider.Editable = settings.ChromaticEnabled || !DisableInactiveSliders;
        displayBackgroundParticlesToggle.ButtonPressed = settings.DisplayBackgroundParticles;
        displayMicrobeBackgroundDistortionToggle.ButtonPressed = settings.MicrobeDistortionStrength.Value > 0;
        lowQualityBackgroundBlurToggle.ButtonPressed = settings.MicrobeBackgroundBlurLowQuality;
        microbeCurrentParticles.Selected = CurrentParticlesModeToIndex(settings.MicrobeCurrentParticles);
        microbeRippleEffect.ButtonPressed = settings.MicrobeRippleEffect;
        guiLightEffectsToggle.ButtonPressed = settings.GUILightEffectsEnabled;
        displayMenu3DBackgroundsToggle.ButtonPressed = settings.Menu3DBackgroundEnabled;
        bloomEffectToggle.ButtonPressed = settings.BloomEnabled;
        bloomSlider.Editable = settings.BloomEnabled || !DisableInactiveSliders;
        blurSlider.Value = settings.MicrobeBackgroundBlurStrength;

        DisplayResolution();
        UpdateRenderScale();
        UpdateMSAAVisibility();
    }

    private void SwitchMode(OptionsMode mode)
    {
        switch (mode)
        {
            case OptionsMode.MainMenu:
            {
                tutorialsEnabledContainer.Hide();
                optionsMode = OptionsMode.MainMenu;
                break;
            }

            case OptionsMode.InGame:
            {
                // Current game tutorial option shouldn't be visible in freebuild mode.
                if (!gameProperties!.FreeBuild)
                {
                    tutorialsEnabledContainer.Show();
                }
                else
                {
                    tutorialsEnabledContainer.Hide();
                }

                optionsMode = OptionsMode.InGame;
                break;
            }

            default:
                throw new ArgumentException("Options menu SwitchMode called with an invalid mode argument");
        }
    }

    /// <summary>
    ///   Refreshes the list of available displays. Needs to be called before the list is displayed.
    /// </summary>
    private void RefreshDisplayCache()
    {
        displaysCache.Clear();

        var count = DisplayServer.GetScreenCount();

        displaysCache.Add(new DisplayInfo(-1, new LocalizedString("MONITOR_AUTO")));

        for (int i = 0; i < count; ++i)
        {
            displaysCache.Add(new DisplayInfo(i, new LocalizedString("MONITOR_IDENTIFIER", i + 1)));
        }
    }

    /// <summary>
    ///   Displays the list of monitors available on the system.
    /// </summary>
    private void DisplayDisplayList()
    {
        if (displaysCache.Count < 1)
            GD.PrintErr("Displays list is not initialized");

        display.Clear();
        foreach (var displayInfo in displaysCache)
        {
            display.AddItem(displayInfo.Name.ToString(), displayInfo.Id);
        }

        // Make sure the selection index is remembered
        UpdateDisplay();
    }

    /// <summary>
    ///   Displays the current viewport resolution
    /// </summary>
    private void DisplayResolution()
    {
        if (resolution == null)
            return;

        var screenResolution = DisplayServer.WindowGetSize().AsFloats() * DisplayServer.ScreenGetScale();

        // Apply scaling
        var scale = renderScale.Value;

        var adjusted = screenResolution * (float)scale;

        resolution.Text = Localization.Translate("AUTO_RESOLUTION")
            .FormatSafe(Math.Round(adjusted.X), Math.Round(adjusted.Y));
    }

    /// <summary>
    ///   Displays the GPU name, the display driver name and used video memory
    /// </summary>
    private void DisplayGpuInfo()
    {
        gpuName.Text = RenderingServer.GetVideoAdapterName();

        switch (FeatureInformation.GetVideoDriver())
        {
            case FeatureInformation.VideoDriver.Vulkan:
                usedRendererName.Text = Localization.Translate("DISPLAY_DRIVER_VULKAN");
                break;
            case FeatureInformation.VideoDriver.Opengl3:
                usedRendererName.Text = Localization.Translate("DISPLAY_DRIVER_OPENGL");
                break;
            case FeatureInformation.VideoDriver.D3D12:
                usedRendererName.Text = Localization.Translate("DISPLAY_DRIVER_DIRECT3D");
                break;
            case FeatureInformation.VideoDriver.Metal:
                usedRendererName.Text = Localization.Translate("DISPLAY_DRIVER_METAL");
                break;
            default:
                // An unknown display driver is being used
                usedRendererName.Text = Localization.Translate("UNKNOWN_DISPLAY_DRIVER");
                break;
        }

        float videoMemoryInMebibytes = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed);

        // Convert to mebibytes
        videoMemoryInMebibytes /= Constants.MEBIBYTE;

        // Round to 2 places after the floating point
        videoMemory.Text = Localization.Translate("VIDEO_MEMORY_MIB")
            .FormatSafe(Math.Round(videoMemoryInMebibytes, 2));
    }

    private void UpdateGUIScale(Settings settings)
    {
        currentGUIScaleDisplay.Text = Localization.Translate("PERCENTAGE_VALUE")
            .FormatSafe(Math.Round(settings.GUIScale.Value * 100, 1));
    }

    private void OnTranslationsChanged()
    {
        BuildInputRebindControls();
        UpdateDefaultAudioOutputDeviceText();
        DisplayResolution();
        DisplayGpuInfo();
        UpdateGUIScale(Settings.Instance);

        // The options menu associated with the pause menu is not always initialized, as such we don't need to update
        // the display options if not required
        if (displaysCache.Count > 0)
        {
            DisplayDisplayList();
        }

        // Calculate and set the minimum size of the tab buttons, as their size may have changed with the new language.
        // Has to use a callback as the buttons do not finish resizing until later in the frame.
        // Not entirely sure why, to be honest, but this only runs when the language changes, so it should be fine
        Invoke.Instance.Perform(tabButtons.SetCustomMinimumSize);
    }

    /// <summary>
    ///   Changes the active settings tab that is displayed or returns if the tab is already active.
    /// </summary>
    private void ChangeSettingsTab(string newTabName)
    {
        // Convert from the string binding to an enum.
        OptionsTab selection = (OptionsTab)Enum.Parse(typeof(OptionsTab), newTabName);

        // Pressing the same button that's already active, so just return.
        if (selection == selectedOptionsTab)
            return;

        graphicsTab.Hide();
        soundTab.Hide();
        performanceTab.Hide();
        inputsTab.Hide();
        miscTab.Hide();

        var invalidNodePath = new NodePath();
        backButton.FocusNeighborTop = invalidNodePath;
        backButton.FocusPrevious = invalidNodePath;

        switch (selection)
        {
            case OptionsTab.Graphics:
                graphicsTab.Show();
                graphicsButton.ButtonPressed = true;
                break;
            case OptionsTab.Sound:
                soundTab.Show();
                soundButton.ButtonPressed = true;
                break;
            case OptionsTab.Performance:
                performanceTab.Show();
                performanceButton.ButtonPressed = true;
                break;
            case OptionsTab.Inputs:
            {
                inputsTab.Show();
                inputsButton.ButtonPressed = true;

                // This needs different neighbours here to not mess with the inputs list as badly
                var neighbourPath = mouseAxisSensitivitiesBound.GetPath();
                backButton.FocusNeighborTop = neighbourPath;
                backButton.FocusPrevious = neighbourPath;

                break;
            }

            case OptionsTab.Miscellaneous:
                miscTab.Show();
                miscButton.ButtonPressed = true;
                break;
            default:
                GD.PrintErr("Invalid tab");
                break;
        }

        GUICommon.Instance.PlayButtonPressSound();
        selectedOptionsTab = selection;
    }

    /// <summary>
    ///   Converts the slider value (0-100) to a dB adjustment for a sound channel
    /// </summary>
    private float ConvertSoundBarToDb(float value)
    {
        return Mathf.LinearToDb(value / 100.0f);
    }

    private float ConvertDbToSoundBar(float value)
    {
        return Mathf.DbToLinear(value) * 100.0f;
    }

    private int CloudIntervalToIndex(float interval)
    {
        if (interval < 0.020f)
            return 0;

        if (interval == 0.020f)
            return 1;

        if (interval <= 0.040f)
            return 2;

        if (interval <= 0.1f)
            return 3;

        if (interval > 0.1f)
            return 4;

        GD.PrintErr("invalid cloud interval value");
        return -1;
    }

    private float CloudIndexToInterval(int index)
    {
        switch (index)
        {
            case 0:
                return 0;
            case 1:
                return 0.020f;
            case 2:
                return 0.040f;
            case 3:
                return 0.1f;
            case 4:
                return 0.25f;
            default:
                GD.PrintErr("invalid cloud interval index");
                return 0.040f;
        }
    }

    private int CloudResolutionToIndex(int resolution)
    {
        if (resolution <= 1)
        {
            return 0;
        }

        if (resolution <= 2)
        {
            return 1;
        }

        return 2;
    }

    private int CloudIndexToResolution(int index)
    {
        switch (index)
        {
            case 0:
                return 1;
            case 1:
                return 2;
            case 2:
                return 4;
            default:
                GD.PrintErr("invalid cloud resolution index");
                return 2;
        }
    }

    private int MaxEntitiesIndexToValue(int index)
    {
        switch (index)
        {
            case 0:
                return Constants.TINY_MAX_SPAWNED_ENTITIES;
            case 1:
                return Constants.VERY_SMALL_MAX_SPAWNED_ENTITIES;
            case 2:
                return Constants.SMALL_MAX_SPAWNED_ENTITIES;
            case 3:
                return Constants.NORMAL_MAX_SPAWNED_ENTITIES;
            case 4:
                return Constants.LARGE_MAX_SPAWNED_ENTITIES;
            case 5:
                return Constants.VERY_LARGE_MAX_SPAWNED_ENTITIES;
            case 6:
                return Constants.HUGE_MAX_SPAWNED_ENTITIES;
            case 7:
                return Constants.EXTREME_MAX_SPAWNED_ENTITIES;
            default:
                GD.PrintErr("invalid max entities count index");
                return Constants.NORMAL_MAX_SPAWNED_ENTITIES;
        }
    }

    private int MaxEntitiesValueToIndex(int value)
    {
        switch (value)
        {
            case Constants.TINY_MAX_SPAWNED_ENTITIES:
                return 0;
            case Constants.VERY_SMALL_MAX_SPAWNED_ENTITIES:
                return 1;
            case Constants.SMALL_MAX_SPAWNED_ENTITIES:
                return 2;
            case Constants.NORMAL_MAX_SPAWNED_ENTITIES:
                return 3;
            case Constants.LARGE_MAX_SPAWNED_ENTITIES:
                return 4;
            case Constants.VERY_LARGE_MAX_SPAWNED_ENTITIES:
                return 5;
            case Constants.HUGE_MAX_SPAWNED_ENTITIES:
                return 6;
            case Constants.EXTREME_MAX_SPAWNED_ENTITIES:
                return 7;
            default:
            {
                GD.PrintErr("invalid max entities count value (using closest value)");
                return MaxEntitiesValueToIndex(ListUtils.FindClosestValue(value, Constants.TINY_MAX_SPAWNED_ENTITIES,
                    Constants.VERY_SMALL_MAX_SPAWNED_ENTITIES, Constants.SMALL_MAX_SPAWNED_ENTITIES,
                    Constants.NORMAL_MAX_SPAWNED_ENTITIES, Constants.LARGE_MAX_SPAWNED_ENTITIES,
                    Constants.VERY_LARGE_MAX_SPAWNED_ENTITIES, Constants.HUGE_MAX_SPAWNED_ENTITIES,
                    Constants.EXTREME_MAX_SPAWNED_ENTITIES));
            }
        }
    }

    private int DisplayModeToIndex(Settings.DisplayModeEnum mode)
    {
        switch (mode)
        {
            case Settings.DisplayModeEnum.Windowed:
                return 0;
            case Settings.DisplayModeEnum.Fullscreen:
                return 1;
            case Settings.DisplayModeEnum.ExclusiveFullscreen:
                return 2;
            default:
                GD.PrintErr("invalid display mode value");
                return 0;
        }
    }

    private Settings.DisplayModeEnum DisplayIndexToEnum(int index)
    {
        switch (index)
        {
            case 0:
                return Settings.DisplayModeEnum.Windowed;
            case 1:
                return Settings.DisplayModeEnum.Fullscreen;
            case 2:
                return Settings.DisplayModeEnum.ExclusiveFullscreen;
            default:
                GD.PrintErr("invalid display mode index");
                return Settings.DisplayModeEnum.Windowed;
        }
    }

    private int MSAAResolutionToIndex(Viewport.Msaa resolution)
    {
        if (resolution == Viewport.Msaa.Disabled)
            return 0;

        if (resolution == Viewport.Msaa.Msaa2X)
            return 1;

        if (resolution == Viewport.Msaa.Msaa4X)
            return 2;

        if (resolution == Viewport.Msaa.Msaa8X)
            return 3;

        GD.PrintErr("invalid MSAA resolution value");
        return 0;
    }

    private Viewport.Msaa MSAAIndexToResolution(int index)
    {
        switch (index)
        {
            case 0:
                return Viewport.Msaa.Disabled;
            case 1:
                return Viewport.Msaa.Msaa2X;
            case 2:
                return Viewport.Msaa.Msaa4X;
            case 3:
                return Viewport.Msaa.Msaa8X;
            default:
                GD.PrintErr("invalid MSAA resolution index");
                return Viewport.Msaa.Disabled;
        }
    }

    private int AnisotropicFilterLevelToIndex(Viewport.AnisotropicFiltering level)
    {
        if (level == Viewport.AnisotropicFiltering.Disabled)
            return 0;

        if (level == Viewport.AnisotropicFiltering.Anisotropy2X)
            return 1;

        if (level == Viewport.AnisotropicFiltering.Anisotropy4X)
            return 2;

        if (level == Viewport.AnisotropicFiltering.Anisotropy8X)
            return 3;

        if (level == Viewport.AnisotropicFiltering.Anisotropy16X)
            return 4;

        GD.PrintErr("invalid anisotropic filtering level index");
        return 3;
    }

    private Viewport.AnisotropicFiltering AnisotropicFilteringIndexToLevel(int index)
    {
        switch (index)
        {
            case 0:
                return Viewport.AnisotropicFiltering.Disabled;
            case 1:
                return Viewport.AnisotropicFiltering.Anisotropy2X;
            case 2:
                return Viewport.AnisotropicFiltering.Anisotropy4X;
            case 3:
                return Viewport.AnisotropicFiltering.Anisotropy8X;
            case 4:
                return Viewport.AnisotropicFiltering.Anisotropy16X;
            default:
                GD.PrintErr("invalid anisotropic filtering level index");
                return Viewport.AnisotropicFiltering.Anisotropy8X;
        }
    }

    private int MaxFPSValueToIndex(int value)
    {
        switch (value)
        {
            case 30:
                return 0;
            case 60:
                return 1;
            case 90:
                return 2;
            case 120:
                return 3;
            case 144:
                return 4;
            case 240:
                return 5;
            case 360:
                return 6;
            case 1000:
                return 7;
            case 0:
                return 8;
            default:
                GD.PrintErr("invalid max frames per second value");
                return 6;
        }
    }

    private int MaxFPSIndexToValue(int index)
    {
        switch (index)
        {
            case 0:
                return 30;
            case 1:
                return 60;
            case 2:
                return 90;
            case 3:
                return 120;
            case 4:
                return 144;
            case 5:
                return 240;
            case 6:
                return 360;
            case 7:
                return 1000;
            case 8:
                return 0;
            default:
                GD.PrintErr("invalid max frames per second index");
                return 360;
        }
    }

    private int ShaderQualityValueToIndex(Settings.ShaderQualityEnum value)
    {
        switch (value)
        {
            case Settings.ShaderQualityEnum.Low:
                return 0;
            case Settings.ShaderQualityEnum.High:
                return 1;
            default:
                GD.PrintErr("invalid shader quality value");
                return 0;
        }
    }

    private Settings.ShaderQualityEnum ShaderQualityIndexToValue(int index)
    {
        switch (index)
        {
            case 0:
                return Settings.ShaderQualityEnum.Low;
            case 1:
                return Settings.ShaderQualityEnum.High;
            default:
                GD.PrintErr("invalid shader quality index");
                return Settings.ShaderQualityEnum.Low;
        }
    }

    private int ShadowResolutionValueToIndex(int value)
    {
        switch (value)
        {
            case 32:
                return 0;
            case 128:
                return 1;
            case 512:
                return 2;
            case 1024:
                return 3;
            case 2048:
                return 4;
            case 4096:
                return 5;
            default:
                GD.PrintErr("invalid shadow resolution value");
                return 4;
        }
    }

    private int ShadowResolutionIndexToValue(int index)
    {
        switch (index)
        {
            case 0:
                return 32;
            case 1:
                return 128;
            case 2:
                return 512;
            case 3:
                return 1024;
            case 4:
                return 2048;
            case 5:
                return 4096;
            default:
                GD.PrintErr("invalid shadow resolution index");
                return 2048;
        }
    }

    private int ShadowFilteringValueToIndex(RenderingServer.ShadowQuality shadowFiltering)
    {
        switch (shadowFiltering)
        {
            case RenderingServer.ShadowQuality.Hard:
                return 0;
            case RenderingServer.ShadowQuality.SoftVeryLow:
                return 1;
            case RenderingServer.ShadowQuality.SoftLow:
                return 2;
            case RenderingServer.ShadowQuality.SoftMedium:
                return 3;
            case RenderingServer.ShadowQuality.SoftHigh:
                return 4;
            case RenderingServer.ShadowQuality.SoftUltra:
                return 5;
            default:
                GD.PrintErr("invalid shadow filtering value");
                return 3;
        }
    }

    private RenderingServer.ShadowQuality ShadowFilteringIndexToValue(int index)
    {
        switch (index)
        {
            case 0:
                return RenderingServer.ShadowQuality.Hard;
            case 1:
                return RenderingServer.ShadowQuality.SoftVeryLow;
            case 2:
                return RenderingServer.ShadowQuality.SoftLow;
            case 3:
                return RenderingServer.ShadowQuality.SoftMedium;
            case 4:
                return RenderingServer.ShadowQuality.SoftHigh;
            case 5:
                return RenderingServer.ShadowQuality.SoftUltra;
            default:
                GD.PrintErr("invalid shadow filtering index");
                return RenderingServer.ShadowQuality.SoftMedium;
        }
    }

    private int UpscalingMethodValueToIndex(Settings.UpscalingMode value)
    {
        switch (value)
        {
            case Settings.UpscalingMode.Bilinear:
                return 0;
            case Settings.UpscalingMode.Fsr1:
                return 1;
            case Settings.UpscalingMode.Fsr2:
                return 2;
            default:
                GD.PrintErr("invalid upscaling method value");
                return 0;
        }
    }

    private Settings.UpscalingMode UpscalingMethodIndexToValue(int index)
    {
        switch (index)
        {
            case 0:
                return Settings.UpscalingMode.Bilinear;
            case 1:
                return Settings.UpscalingMode.Fsr1;
            case 2:
                return Settings.UpscalingMode.Fsr2;
            default:
                GD.PrintErr("invalid upscaling index");
                return Settings.UpscalingMode.Bilinear;
        }
    }

    private int AntiAliasingModeToIndex(Settings.AntiAliasingMode value)
    {
        switch (value)
        {
            case Settings.AntiAliasingMode.MSAA:
                return 0;
            case Settings.AntiAliasingMode.TemporalAntiAliasing:
                return 1;
            case Settings.AntiAliasingMode.MSAAAndTemporal:
                return 2;
            case Settings.AntiAliasingMode.ScreenSpaceFx:
                return 3;
            case Settings.AntiAliasingMode.Disabled:
                return 4;
            default:
                GD.PrintErr("invalid anti-aliasing value");
                return 0;
        }
    }

    private Settings.AntiAliasingMode AntiAliasingIndexToValue(int index)
    {
        switch (index)
        {
            case 0:
                return Settings.AntiAliasingMode.MSAA;
            case 1:
                return Settings.AntiAliasingMode.TemporalAntiAliasing;
            case 2:
                return Settings.AntiAliasingMode.MSAAAndTemporal;
            case 3:
                return Settings.AntiAliasingMode.ScreenSpaceFx;
            case 4:
                return Settings.AntiAliasingMode.Disabled;
            default:
                GD.PrintErr("invalid anti-aliasing index");
                return Settings.AntiAliasingMode.MSAA;
        }
    }

    private int CurrentParticlesModeToIndex(Settings.MicrobeCurrentParticlesMode mode)
    {
        switch (mode)
        {
            case Settings.MicrobeCurrentParticlesMode.All:
                return 0;
            case Settings.MicrobeCurrentParticlesMode.OnlyCircles:
                return 1;
            case Settings.MicrobeCurrentParticlesMode.None:
                return 2;
            default:
                GD.PrintErr("invalid current particles mode value");
                return 0;
        }
    }

    private Settings.MicrobeCurrentParticlesMode CurrentParticlesIndexToMode(int index)
    {
        switch (index)
        {
            case 0:
                return Settings.MicrobeCurrentParticlesMode.All;
            case 1:
                return Settings.MicrobeCurrentParticlesMode.OnlyCircles;
            case 2:
                return Settings.MicrobeCurrentParticlesMode.None;
            default:
                GD.PrintErr("invalid current particles mode index");
                return Settings.MicrobeCurrentParticlesMode.All;
        }
    }

    /// <summary>
    ///   The sensitivity bars go from 0 to 100, but those aren't suitable scales for the input values so this converts
    ///   between them
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     The reason this is done is that Godot sliders really don't like having really small fractions in them
    ///   </para>
    /// </remarks>
    /// <param name="value">The input sensitivity value</param>
    /// <returns>Value in range 0-100 to be used for a slider</returns>
    private int MouseInputSensitivityToBarValue(float value)
    {
        int converted = (int)(value / Constants.MOUSE_INPUT_SENSITIVITY_STEP);

        return Math.Clamp(converted, 0, 100);
    }

    /// <summary>
    ///   Variant of <see cref="MouseInputSensitivityToBarValue"/> for controller inputs
    /// </summary>
    private float MouseInputBarValueToSensitivity(float value)
    {
        return value * Constants.MOUSE_INPUT_SENSITIVITY_STEP;
    }

    private int ControllerInputSensitivityToBarValue(float value)
    {
        int converted = (int)(value / Constants.CONTROLLER_INPUT_SENSITIVITY_STEP);

        return Math.Clamp(converted, 0, 100);
    }

    private float ControllerInputBarValueToSensitivity(float value)
    {
        return value * Constants.CONTROLLER_INPUT_SENSITIVITY_STEP;
    }

    private int MouseInputScalingToIndex(MouseInputScaling scaling)
    {
        switch (scaling)
        {
            case MouseInputScaling.None:
                return 0;
            case MouseInputScaling.Scale:
                return 1;
            case MouseInputScaling.ScaleReverse:
                return 2;
        }

        GD.PrintErr("invalid MouseInputScaling value");
        return 0;
    }

    private MouseInputScaling MouseInputScalingIndexToEnum(int index)
    {
        switch (index)
        {
            case 0:
                return MouseInputScaling.None;
            case 1:
                return MouseInputScaling.Scale;
            case 2:
                return MouseInputScaling.ScaleReverse;
            default:
                GD.PrintErr("invalid MouseInputScaling index");
                return MouseInputScaling.ScaleReverse;
        }
    }

    /// <summary>
    ///   Returns whether current settings match their saved originals. Settings that are
    ///   inactive due to a different options menu mode will not be used in the comparison.
    /// </summary>
    private bool CompareSettings()
    {
        // Compare global settings.
        if (Settings.Instance != savedSettings)
            return false;

        // If we're in game we need to compare the tutorials enabled state as well.
        if (optionsMode == OptionsMode.InGame)
        {
            if (gameProperties!.TutorialState.Enabled != savedTutorialsEnabled)
            {
                return false;
            }
        }

        // All active settings match.
        return true;
    }

    private void UpdateResetSaveButtonState()
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        // Enable the save and reset buttons if the current setting values differ from the saved ones.
        bool result = CompareSettings();

        resetButton.Disabled = result;
        saveButton.Disabled = result;
    }

    private void UpdateDefaultAudioOutputDeviceText()
    {
        // Only update the text when the button is populated (otherwise this triggers an error when exiting the editor)
        if (audioOutputDeviceSelection.ItemCount > 0)
        {
            audioOutputDeviceSelection.SetItemText(0, Localization.Translate("DEFAULT_AUDIO_OUTPUT_DEVICE"));
        }
    }

    private void LoadAudioOutputDevices()
    {
        foreach (var audioOutputDevice in AudioOutputDevices)
        {
            audioOutputDeviceSelection.AddItem(audioOutputDevice);
        }

        UpdateDefaultAudioOutputDeviceText();
    }

    private void LoadLanguages()
    {
        foreach (var locale in Languages)
        {
            var currentCulture = Settings.GetCultureInfo(locale);
            var native = Settings.GetLanguageNativeNameOverride(locale) ?? currentCulture.NativeName;
            languageSelection.AddItem(locale + " - " + native);
        }
    }

    private void LoadScreenEffects()
    {
        var screenEffects = SimulationParameters.Instance.GetAllScreenEffects();

        foreach (var effect in screenEffects.OrderBy(p => p.Index))
        {
            // The untranslated name will be translated automatically by Godot during runtime
            screenEffectSelect.AddItem(effect.UntranslatedName);
        }
    }

    private void UpdateCurrentLanguageProgress()
    {
        string locale = TranslationServer.GetLocale();
        float progress = 100 * SimulationParameters.Instance.GetTranslationsInfo().TranslationProgress[locale];

        string textFormat;

        if (progress >= 0 && progress < Constants.TRANSLATION_VERY_INCOMPLETE_THRESHOLD)
        {
            textFormat = Localization.Translate("LANGUAGE_TRANSLATION_PROGRESS_REALLY_LOW");
        }
        else if (progress >= 0 && progress < Constants.TRANSLATION_INCOMPLETE_THRESHOLD)
        {
            textFormat = Localization.Translate("LANGUAGE_TRANSLATION_PROGRESS_LOW");
        }
        else
        {
            textFormat = Localization.Translate("LANGUAGE_TRANSLATION_PROGRESS");
        }

        languageProgressLabel.Text = textFormat.FormatSafe(MathF.Floor(progress));
    }

    // GUI Control Callbacks

    private void OnBackPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        Exit();
    }

    private bool Exit()
    {
        // If any settings have been changed, show a dialogue asking if the changes should be kept or
        // discarded.
        if (!CompareSettings())
        {
            backConfirmationBox.PopupCenteredShrink();
            return false;
        }

        ClearInputRebindingControls();
        EmitSignal(SignalName.OnOptionsClosed);
        return true;
    }

    private void UpdateDetectedCPUCount()
    {
        detectedCPUCount.Text = TaskExecutor.CPUCount.ToString(CultureInfo.CurrentCulture);

        threadCountSlider.MinValue = TaskExecutor.MinimumThreadCount;
        threadCountSlider.MaxValue = TaskExecutor.MaximumThreadCount;
        nativeThreadCountSlider.MinValue = 1;
        nativeThreadCountSlider.MaxValue = TaskExecutor.MaximumThreadCount;

        int threads;

        if (Settings.Instance.UseManualThreadCount)
        {
            threads = Settings.Instance.ThreadCount;
        }
        else
        {
            threads = TaskExecutor.GetWantedThreadCount(Settings.Instance.AssumeCPUHasHyperthreading,
                Settings.Instance.RunAutoEvoDuringGamePlay);

            activeThreadCount.Text = threads.ToString(CultureInfo.CurrentCulture);
            threadCountSlider.Value = threads;
        }

        int nativeThreads;

        if (!Settings.Instance.UseManualNativeThreadCount.Value)
        {
            nativeThreads = TaskExecutor.CalculateNativeThreadCountFromManagedThreads(threads);
            nativeThreadCountSlider.Value = nativeThreads;
        }
        else
        {
            nativeThreads = Settings.Instance.NativeThreadCount;
        }

        activeThreadCount.Text = $"{threads}+{nativeThreads}";
    }

    private void UpdateCurrentCacheSize()
    {
        var wantedDisplay = Math.Round((double)DiskCache.Instance.TotalCacheSize / Constants.MEBIBYTE, 1);

        if (Math.Abs(wantedDisplay - displayedCacheSize) > 0.01)
        {
            displayedCacheSize = wantedDisplay;
            currentCacheSize.Text = Localization.Translate("MIB_VALUE").FormatSafe(wantedDisplay);
        }
    }

    private void UpdateDismissedNoticeCount()
    {
        dismissedNoticeCount.Text = Settings.Instance.PermanentlyDismissedNotices.Value.Count.ToString();
    }

    private void UpdateShownCommit()
    {
        var info = SimulationParameters.Instance.GetBuildInfoIfExists();

#if DEBUG
        var prefix = Localization.Translate("UNCERTAIN_VERSION_WARNING") + "\n";
#else
        var prefix = string.Empty;
#endif

        if (info == null)
        {
            builtAtLabel.Text = string.Empty;

            if (!string.IsNullOrEmpty(Constants.VersionCommit))
            {
                commitLabel.Text = Constants.VersionCommit;
                return;
            }

            commitLabel.Text = Localization.Translate("UNKNOWN_VERSION");
            return;
        }

        commitLabel.Text = prefix + info.Commit;

        var time = info.BuiltAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        builtAtLabel.Text = time;
    }

    private void OnResetPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        // Restore and apply the old saved settings.
        Settings.Instance.LoadFromObject(savedSettings);
        Settings.Instance.ApplyAll();
        isProgrammaticControlUpdateInProgress = true;
        ApplySettingsToControlsInternal(Settings.Instance);

        if (optionsMode == OptionsMode.InGame)
        {
            gameProperties!.TutorialState.Enabled = savedTutorialsEnabled;
            tutorialsEnabled.ButtonPressed = savedTutorialsEnabled;
        }

        isProgrammaticControlUpdateInProgress = false;

        UpdateResetSaveButtonState();
    }

    private void OnSavePressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        // Save the new settings to the config file.
        if (!Settings.Instance.Save())
        {
            GD.PrintErr("Failed to save new options menu settings to configuration file.");
            errorAcceptBox.PopupCenteredShrink();
            return;
        }

        // Copy over the new saved settings.
        savedSettings = Settings.Instance.Clone();

        if (optionsMode == OptionsMode.InGame)
            savedTutorialsEnabled = gameProperties!.TutorialState.Enabled;

        UpdateResetSaveButtonState();
    }

    private void OnDefaultsPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        defaultsConfirmationBox.PopupCenteredShrink();
    }

    private void BackSaveSelected()
    {
        // Save the new settings to the config file.
        if (!Settings.Instance.Save())
        {
            GD.PrintErr("Failed to save new options menu settings to configuration file.");
            backConfirmationBox.Hide();
            errorAcceptBox.PopupCenteredShrink();

            return;
        }

        // Copy over the new saved settings.
        savedSettings = Settings.Instance.Clone();
        backConfirmationBox.Hide();

        UpdateResetSaveButtonState();
        EmitSignal(SignalName.OnOptionsClosed);
    }

    private void BackDiscardSelected()
    {
        Settings.Instance.LoadFromObject(savedSettings);
        Settings.Instance.ApplyAll();
        isProgrammaticControlUpdateInProgress = true;
        ApplySettingsToControlsInternal(Settings.Instance);

        if (optionsMode == OptionsMode.InGame)
        {
            gameProperties!.TutorialState.Enabled = savedTutorialsEnabled;
            tutorialsEnabled.ButtonPressed = savedTutorialsEnabled;
        }

        isProgrammaticControlUpdateInProgress = false;

        backConfirmationBox.Hide();

        UpdateResetSaveButtonState();
        EmitSignal(SignalName.OnOptionsClosed);
    }

    private void BackCancelSelected()
    {
        backConfirmationBox.Hide();
    }

    private void InputDefaultsConfirm()
    {
        // TODO: should this also reset the input sensitivity values? currently this only resets key bindings
        // and the button text has been updated to reflect this
        Settings.Instance.CurrentControls.Value = Settings.GetDefaultControls();
        Settings.Instance.ApplyInputSettings();
        BuildInputRebindControls();

        UpdateResetSaveButtonState();
    }

    private void DefaultsConfirmSelected()
    {
        // Sets active settings to default values and applies them to the options controls.
        Settings.Instance.LoadDefaults();
        Settings.Instance.ApplyAll();
        ApplySettingsToControls(Settings.Instance);

        UpdateResetSaveButtonState();
    }

    // Graphics Button Callbacks
    private void OnDisplayModeSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.DisplayMode.Value = DisplayIndexToEnum(index);
        Settings.Instance.ApplyWindowSettings();

        UpdateResetSaveButtonState();
    }

    private void OnVSyncToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VSync.Value = pressed;
        Settings.Instance.ApplyWindowSettings();

        UpdateResetSaveButtonState();
    }

    private void UpdateSelectedGraphicsPresetIfNeeded()
    {
        var wanted = CalculateGraphicsPreset(Settings.Instance);

        // This is a Godot property, which is why we check before applying.
        if (graphicsPreset.Selected != wanted)
        {
            graphicsPreset.Selected = wanted;
        }
    }

    private int CalculateGraphicsPreset(Settings settings)
    {
        switch (GraphicsPresets.GetPreset(settings))
        {
            case GraphicsPresets.Preset.Custom:
                return 0;
            case GraphicsPresets.Preset.VeryLow:
                return 1;
            case GraphicsPresets.Preset.Low:
                return 2;
            case GraphicsPresets.Preset.Medium:
                return 3;
            case GraphicsPresets.Preset.High:
                return 4;
            case GraphicsPresets.Preset.VeryHigh:
                return 5;
            default:
                // This shouldn't happen, so making an extra call to GetPreset shouldn't matter here
                GD.PrintErr("Unknown graphics preset: " + GraphicsPresets.GetPreset(settings));
                return 0;
        }
    }

    private void OnGraphicsPresetSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        var preset = GraphicsPresets.Preset.Custom;

        switch (index)
        {
            case 0:
                preset = GraphicsPresets.Preset.Custom;
                break;
            case 1:
                preset = GraphicsPresets.Preset.VeryLow;
                break;
            case 2:
                preset = GraphicsPresets.Preset.Low;
                break;
            case 3:
                preset = GraphicsPresets.Preset.Medium;
                break;
            case 4:
                preset = GraphicsPresets.Preset.High;
                break;
            case 5:
                preset = GraphicsPresets.Preset.VeryHigh;
                break;
            default:
                GD.PrintErr("Invalid graphics preset index: ", index);
                break;
        }

        if (preset == GraphicsPresets.Preset.Custom)
        {
            // Custom requires no handling
            return;
        }

        // Otherwise we want to apply the preset
        GD.Print("Applying graphics preset: " + preset);
        GraphicsPresets.ApplyPreset(preset, Settings.Instance);

        // And we need to re-apply the GUI control state for the graphics presets
        ApplyGraphicsPresetOptionsToControls(Settings.Instance);

        Settings.Instance.ApplyGraphicsSettings();
        UpdateResetSaveButtonState();
    }

    private void OnAntiAliasingModeSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.AntiAliasing.Value = AntiAliasingIndexToValue(index);
        Settings.Instance.ApplyGraphicsSettings();

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
        UpdateMSAAVisibility();
    }

    private void UpdateMSAAVisibility()
    {
        msaaSection.Visible =
            Settings.Instance.AntiAliasing.Value is Settings.AntiAliasingMode.MSAA
                or Settings.AntiAliasingMode.MSAAAndTemporal;
    }

    private void UpdateDisplay()
    {
        var currentDisplay = Settings.Instance.SelectedDisplayIndex.Value;

        var index = -1;

        for (var i = 0; i < displaysCache.Count; ++i)
        {
            var displayInfo = displaysCache[i];
            if (displayInfo.Id == currentDisplay)
            {
                index = i;
                break;
            }
        }

        display.Selected = index;
    }

    private void OnMSAAResolutionSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MSAAResolution.Value = MSAAIndexToResolution(index);
        Settings.Instance.ApplyGraphicsSettings();

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnAnisotropicFilteringSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.AnisotropicFilterLevel.Value = AnisotropicFilteringIndexToLevel(index);
        Settings.Instance.ApplyGraphicsSettings();

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnMaxFramesPerSecondSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MaxFramesPerSecond.Value = MaxFPSIndexToValue(index);
        Settings.Instance.ApplyGraphicsSettings();

        UpdateResetSaveButtonState();
    }

    private void OnRenderScaleChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.RenderScale.Value = value;
        Settings.Instance.ApplyGraphicsSettings();

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
        DisplayResolution();
        UpdateRenderScale();
    }

    private void UpdateRenderScale()
    {
        renderScaleLabel.Text =
            Localization.Translate("PERCENTAGE_VALUE").FormatSafe(Math.Round(renderScale.Value * 100));
    }

    private void OnMonitorSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        if (index < 0 || index >= displaysCache.Count)
        {
            GD.PrintErr("Invalid monitor index selected");
            return;
        }

        var newId = displaysCache[index].Id;

        if (Settings.Instance.SelectedDisplayIndex.Value == newId)
            return;

        Settings.Instance.SelectedDisplayIndex.Value = newId;
        Settings.Instance.ApplyWindowSettings();
        UpdateResetSaveButtonState();
    }

    private void OnUpscalingMethodSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.UpscalingMethod.Value = UpscalingMethodIndexToValue(index);
        Settings.Instance.ApplyGraphicsSettings();

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();

        upscalingSharpening.Editable = Settings.Instance.UpscalingMethod.Value != Settings.UpscalingMode.Bilinear;
    }

    private void OnUpscalingSharpeningChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.UpscalingSharpening.Value = value;
        Settings.Instance.ApplyGraphicsSettings();

        UpdateResetSaveButtonState();
    }

    private void OnColourblindSettingSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ColourblindSetting.Value = index;
        Settings.Instance.ApplyGraphicsSettings();

        UpdateResetSaveButtonState();
    }

    private void OnShaderQualityChanged(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ShaderQuality.Value = ShaderQualityIndexToValue(index);

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnShadowResolutionChanged(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ShadowResolution.Value = ShadowResolutionIndexToValue(index);
        Settings.Instance.ApplyGraphicsSettings();

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnShadowFilteringQualityChanged(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ShadowFilteringQuality.Value = ShadowFilteringIndexToValue(index);
        Settings.Instance.ApplyGraphicsSettings();

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnChromaticAberrationToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ChromaticEnabled.Value = toggle;
        chromaticAberrationSlider.Editable = toggle || !DisableInactiveSliders;

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnChromaticAberrationValueChanged(float amount)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ChromaticAmount.Value = amount;

        UpdateResetSaveButtonState();
    }

    private void OnIncreaseGUIScale()
    {
        Settings.Instance.GUIScale.Value = Math.Min(MaxRenderScale, Settings.Instance.GUIScale.Value + RenderScaleStep);
        Settings.Instance.ApplyGUISettings();

        UpdateGUIScale(Settings.Instance);
        UpdateResetSaveButtonState();
    }

    private void OnDecreaseGUIScale()
    {
        Settings.Instance.GUIScale.Value = Math.Max(MinRenderScale, Settings.Instance.GUIScale.Value - RenderScaleStep);
        Settings.Instance.ApplyGUISettings();

        UpdateGUIScale(Settings.Instance);
        UpdateResetSaveButtonState();
    }

    private void OnDisplayAbilitiesHotBarToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.DisplayAbilitiesHotBar.Value = toggle;

        UpdateResetSaveButtonState();
    }

    private void OnDamageEffectToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ScreenDamageEffect.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnStrainVisibilityModeSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.StrainBarVisibilityMode.Value = (Settings.StrainBarVisibility)index;

        UpdateResetSaveButtonState();
    }

    private int ControllerPromptTypeToIndex(ControllerType controllerType)
    {
        // This is done like this to ensure that invalid values don't get converted to out of range values (for
        // example, when settings might be loaded that were saved by a newer Thrive version)
        switch (controllerType)
        {
            case ControllerType.Automatic:
            case ControllerType.Xbox360:
            case ControllerType.XboxOne:
            case ControllerType.XboxSeriesX:
            case ControllerType.PlayStation3:
            case ControllerType.PlayStation4:
            case ControllerType.PlayStation5:
            {
                return (int)controllerType;
            }

            default:
                GD.PrintErr("Invalid controller type value");
                return 0;
        }
    }

    private ControllerType ControllerIndexToPromptType(int index)
    {
        if (index is >= 0 and <= (int)ControllerType.PlayStation5)
        {
            return (ControllerType)index;
        }

        GD.PrintErr("Invalid controller type index");
        return ControllerType.Automatic;
    }

    private void OnControllerTypeSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ControllerPromptType.Value = ControllerIndexToPromptType(index);

        UpdateResetSaveButtonState();
    }

    private void OnDisplayBackgroundParticlesToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.DisplayBackgroundParticles.Value = toggle;

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnMicrobeBackgroundDistortionToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        if (toggle)
        {
            Settings.Instance.MicrobeDistortionStrength.Value = Constants.DEFAULT_MICROBE_DISTORTION_STRENGHT;
        }
        else
        {
            Settings.Instance.MicrobeDistortionStrength.Value = 0;
        }

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnLowQualityBackgroundBlurToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MicrobeBackgroundBlurLowQuality.Value = toggle;

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnCurrentParticlesOptionSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MicrobeCurrentParticles.Value = CurrentParticlesIndexToMode(index);

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnMicrobeRippleToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MicrobeRippleEffect.Value = toggle;

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnMicrobeCameraTiltToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MicrobeCameraTilt.Value = toggle;

        UpdateResetSaveButtonState();
    }

    private void OnGUILightEffectsToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.GUILightEffectsEnabled.Value = toggle;

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnDisplayPartNamesToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.DisplayPartNames.Value = toggle;

        UpdateResetSaveButtonState();
    }

    private void OnDisplay3DMenuBackgroundsToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.Menu3DBackgroundEnabled.Value = toggle;

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnBloomToggled(bool toggle)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.BloomEnabled.Value = toggle;
        bloomSlider.Editable = toggle || !DisableInactiveSliders;

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    private void OnBloomStrengthChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.BloomStrength.Value = value;

        UpdateResetSaveButtonState();
    }

    private void OnBlurStrengthChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MicrobeBackgroundBlurStrength.Value = value;

        UpdateSelectedGraphicsPresetIfNeeded();
        UpdateResetSaveButtonState();
    }

    // Sound Button Callbacks
    private void OnMasterVolumeChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeMaster.Value = ConvertSoundBarToDb(value);
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnMasterMutedToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeMasterMuted.Value = pressed;
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnMusicVolumeChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeMusic.Value = ConvertSoundBarToDb(value);
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnMusicMutedToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeMusicMuted.Value = pressed;
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnAmbianceVolumeChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeAmbiance.Value = ConvertSoundBarToDb(value);
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnAmbianceMutedToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeAmbianceMuted.Value = pressed;
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnSFXVolumeChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeSFX.Value = ConvertSoundBarToDb(value);
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnSFXMutedToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeSFXMuted.Value = pressed;
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnGUIVolumeChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeGUI.Value = ConvertSoundBarToDb(value);
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    private void OnGUIMutedToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VolumeGUIMuted.Value = pressed;
        Settings.Instance.ApplySoundSettings();

        UpdateResetSaveButtonState();
    }

    // Performance Button Callbacks
    private void OnCloudIntervalSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.CloudUpdateInterval.Value = CloudIndexToInterval(index);

        UpdateResetSaveButtonState();
    }

    private void OnCloudResolutionSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.CloudResolution.Value = CloudIndexToResolution(index);

        UpdateResetSaveButtonState();
    }

    private void OnAlternativeTimescaleChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.AlternativeTimescale.Value = value;

        UpdateResetSaveButtonState();
        UpdateAlternativeTimescale();
    }

    private void UpdateAlternativeTimescale()
    {
        alternativeTimescaleLabel.Text = Convert.ToString(Settings.Instance.AlternativeTimescale.Value,
            CultureInfo.InvariantCulture);
    }

    private void OnAutoEvoToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.RunAutoEvoDuringGamePlay.Value = pressed;

        UpdateResetSaveButtonState();
        UpdateDetectedCPUCount();
    }

    private void OnRunSimulationMultithreadedToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.RunGameSimulationMultithreaded.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnHyperthreadingToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.AssumeCPUHasHyperthreading.Value = pressed;
        Settings.Instance.ApplyThreadSettings();

        UpdateResetSaveButtonState();
        UpdateDetectedCPUCount();
    }

    private void OnManualThreadsToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.UseManualThreadCount.Value = pressed;
        Settings.Instance.ApplyThreadSettings();

        threadCountSlider.Editable = pressed;

        UpdateResetSaveButtonState();
        UpdateDetectedCPUCount();

        // Apply the current value to the slider to make sure it is showing the actual setting value
        if (pressed)
        {
            threadCountSlider.Value = Settings.Instance.ThreadCount.Value;
        }
    }

    private void OnManualThreadCountChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        // Ignore setting these things when we are using automatic thread count to prevent unnecessarily settings
        // being detected as changed
        if (!Settings.Instance.UseManualThreadCount.Value)
            return;

        int threads = Math.Clamp((int)value, TaskExecutor.MinimumThreadCount, TaskExecutor.MaximumThreadCount);
        Settings.Instance.ThreadCount.Value = threads;
        Settings.Instance.ApplyThreadSettings();

        UpdateResetSaveButtonState();
        UpdateDetectedCPUCount();
    }

    private void OnManualNativeThreadsToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.UseManualNativeThreadCount.Value = pressed;
        Settings.Instance.ApplyThreadSettings();

        nativeThreadCountSlider.Editable = pressed;

        UpdateResetSaveButtonState();
        UpdateDetectedCPUCount();

        if (pressed)
        {
            nativeThreadCountSlider.Value = Settings.Instance.NativeThreadCount.Value;
        }
    }

    private void OnManualNativeThreadCountChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        if (!Settings.Instance.UseManualNativeThreadCount.Value)
            return;

        Settings.Instance.NativeThreadCount.Value = (int)value;
        Settings.Instance.ApplyThreadSettings();

        UpdateResetSaveButtonState();
        UpdateDetectedCPUCount();
    }

    private void OnClearDiskCachePressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        GD.Print("Clearing disk cache due to clear button press");
        DiskCache.Instance.Clear();

        UpdateCurrentCacheSize();
    }

    private void OnDiskCachingToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.UseDiskCache.Value = pressed;

        UpdateResetSaveButtonState();
        ApplyCacheSliderEnabledStates();
    }

    private void ApplyCacheSliderEnabledStates()
    {
        bool diskEnabled = Settings.Instance.UseDiskCache.Value;

        maxCacheSizeSlider.Editable = diskEnabled;
        maxMemoryCacheTimeSlider.Editable = diskEnabled;
        maxDiskCacheTimeSlider.Editable = diskEnabled;
        maxMemoryCacheTimeSlider.Editable = diskEnabled;
        maxMemoryOnlyCacheTimeSlider.Editable = !diskEnabled;
    }

    private void OnMaxCacheSizeChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.DiskCacheSize.Value = (long)(Math.Round(value / 1024.0f) * 1024);

        UpdateResetSaveButtonState();
        UpdateMaxCacheSize();
    }

    private void UpdateMaxCacheSize()
    {
        maxCacheSizeLabel.Text = Localization.Translate("MIB_VALUE")
            .FormatSafe(Math.Round((double)Settings.Instance.DiskCacheSize.Value / Constants.MEBIBYTE));
    }

    private void OnDiskCacheDurationChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.DiskCacheMaxTime.Value = (float)Math.Round(value);

        UpdateResetSaveButtonState();
        UpdateMaxDiskCacheItemTime();
    }

    private void UpdateMaxDiskCacheItemTime()
    {
        maxDiskCacheTimeLabel.Text = Math.Round(Settings.Instance.DiskCacheMaxTime.Value / 3600.0, 1) + "h";
    }

    private void OnMemoryMaxItemsChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MemoryCacheMaxSize.Value = (int)value;

        UpdateResetSaveButtonState();
        UpdateMaxMemoryItems();
    }

    private void UpdateMaxMemoryItems()
    {
        maxMemoryItemsLabel.Text = Settings.Instance.MemoryCacheMaxSize.Value.ToString(CultureInfo.CurrentCulture);
    }

    private void OnMemoryDiskCacheTimeChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.DiskMemoryCachePortionTime.Value = (float)Math.Round(value);

        UpdateResetSaveButtonState();
        UpdateDiskMemoryPortionCacheTime();
    }

    private void UpdateDiskMemoryPortionCacheTime()
    {
        maxMemoryCacheTimeLabel.Text = Math.Round(Settings.Instance.DiskMemoryCachePortionTime.Value) + "s";
    }

    private void OnMemoryOnlyCacheTimeChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MemoryOnlyCacheTime.Value = (float)Math.Round(value);

        UpdateResetSaveButtonState();
        UpdateMemoryOnlyCacheTime();
    }

    private void UpdateMemoryOnlyCacheTime()
    {
        maxMemoryOnlyCacheTimeLabel.Text = Math.Round(Settings.Instance.MemoryOnlyCacheTime.Value) + "s";
    }

    private void OnMaxSpawnedEntitiesSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MaxSpawnedEntities.Value = MaxEntitiesIndexToValue(index);

        UpdateResetSaveButtonState();
    }

    // Input Callbacks
    private void OnMouseAxesBoundToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        mouseVerticalSensitivity.Editable = !pressed;
        mouseVerticalSensitivity.FocusMode = pressed ? FocusModeEnum.Click : FocusModeEnum.All;

        if (pressed)
        {
            mouseVerticalSensitivity.Value = mouseHorizontalSensitivity.Value;
        }
    }

    private void OnMouseHorizontalSensitivityChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.HorizontalMouseLookSensitivity.Value = MouseInputBarValueToSensitivity(value);

        if (mouseAxisSensitivitiesBound.ButtonPressed)
        {
            mouseVerticalSensitivity.Value = mouseHorizontalSensitivity.Value;
        }

        UpdateResetSaveButtonState();
    }

    private void OnInvertedMouseHorizontalToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.InvertHorizontalMouseLook.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnMouseVerticalSensitivityChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VerticalMouseLookSensitivity.Value = MouseInputBarValueToSensitivity(value);

        UpdateResetSaveButtonState();
    }

    private void OnInvertedMouseVerticalToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.InvertVerticalMouseLook.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnMouseSensitivityScaleModeSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ScaleMouseInputByWindowSize.Value = MouseInputScalingIndexToEnum(index);

        UpdateResetSaveButtonState();
    }

    private void OnMouseScaleLogicalWindowSizeToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.InputWindowSizeIsLogicalSize.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnControllerAxesBoundToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        controllerVerticalSensitivity.Editable = !pressed;

        if (pressed)
        {
            controllerVerticalSensitivity.Value = controllerHorizontalSensitivity.Value;
        }
    }

    private void OnControllerHorizontalSensitivityChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.HorizontalControllerLookSensitivity.Value = ControllerInputBarValueToSensitivity(value);

        if (controllerAxisSensitivitiesBound.ButtonPressed)
        {
            controllerVerticalSensitivity.Value = value;
        }

        UpdateResetSaveButtonState();
    }

    private void OnInvertedControllerHorizontalToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.InvertHorizontalControllerLook.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnControllerVerticalSensitivityChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.VerticalControllerLookSensitivity.Value = ControllerInputBarValueToSensitivity(value);

        UpdateResetSaveButtonState();
    }

    private void OnInvertedControllerVerticalToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.InvertVerticalControllerLook.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private int Movement2DToIndex(TwoDimensionalMovementMode movementMode)
    {
        switch (movementMode)
        {
            case TwoDimensionalMovementMode.Automatic:
            case TwoDimensionalMovementMode.PlayerRelative:
            case TwoDimensionalMovementMode.ScreenRelative:
                return (int)movementMode;
            default:
                GD.PrintErr("Invalid 2D movement type value");
                return 0;
        }
    }

    private TwoDimensionalMovementMode Movement2DIndexToType(int index)
    {
        if (index is >= 0 and <= (int)TwoDimensionalMovementMode.ScreenRelative)
        {
            return (TwoDimensionalMovementMode)index;
        }

        GD.PrintErr("Invalid movement 2D type index");
        return TwoDimensionalMovementMode.Automatic;
    }

    private void OnMovement2DTypeSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.TwoDimensionalMovement.Value = Movement2DIndexToType(index);

        UpdateResetSaveButtonState();
    }

    private int Movement3DToIndex(ThreeDimensionalMovementMode movementMode)
    {
        switch (movementMode)
        {
            case ThreeDimensionalMovementMode.ScreenRelative:
            case ThreeDimensionalMovementMode.WorldRelative:
                return (int)movementMode;
            default:
                GD.PrintErr("Invalid 3D movement type value");
                return 0;
        }
    }

    private ThreeDimensionalMovementMode Movement3DIndexToMovementType(int index)
    {
        if (index is >= 0 and <= (int)ThreeDimensionalMovementMode.WorldRelative)
        {
            return (ThreeDimensionalMovementMode)index;
        }

        GD.PrintErr("Invalid 3D movement type index");
        return ThreeDimensionalMovementMode.ScreenRelative;
    }

    private void OnMovement3DTypeSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ThreeDimensionalMovement.Value = Movement3DIndexToMovementType(index);

        UpdateResetSaveButtonState();
    }

    private void OnMouseEdgePanToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.PanStrategyViewWithMouse.Value = pressed;
        mouseEdgePanSensitivity.Editable = pressed;
        mouseEdgePanSensitivity.FocusMode = pressed ? FocusModeEnum.All : FocusModeEnum.Click;

        UpdateResetSaveButtonState();
    }

    private void OnMouseEdgePanSensitivityChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.PanStrategyViewMouseSpeed.Value = value;

        UpdateResetSaveButtonState();
    }

    private void OnOpenDeadzoneConfigurationPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        deadzoneConfigurationPopup.PopupCenteredShrink();
    }

    private void OnDeadzoneConfigurationChanged(List<float> deadzones)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ControllerAxisDeadzoneAxes.Value = deadzones;

        UpdateResetSaveButtonState();
    }

    private void OnControlsChanged()
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.CurrentControls.Value = inputBindingEditor.GetCurrentlyPendingControls();
        Settings.Instance.ApplyInputSettings();
        UpdateResetSaveButtonState();
    }

    // Misc Button Callbacks
    private void OnIntroToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.PlayIntroVideo.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnMicrobeIntroToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.PlayMicrobeIntroVideo.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnTutorialsOnNewGameToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.TutorialsEnabled.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnCheatsToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.CheatsEnabled.Value = pressed;
        if (!pressed)
        {
            CheatManager.OnCheatsDisabled();
        }

        UpdateResetSaveButtonState();
    }

    private void OnAutoSaveToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.AutoSaveEnabled.Value = pressed;
        maxAutoSaves.Editable = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnMaxAutoSavesValueChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MaxAutoSaves.Value = (int)value;

        UpdateResetSaveButtonState();
    }

    private void OnMaxQuickSavesValueChanged(float value)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.MaxQuickSaves.Value = (int)value;

        UpdateResetSaveButtonState();
    }

    private void OnTutorialsEnabledToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        if (gameProperties == null)
        {
            GD.PrintErr("Game tutorials toggle signal received but game properties is null");
            return;
        }

        gameProperties.TutorialState.Enabled = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnScreenEffectSelected(int index)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        var effect = SimulationParameters.Instance.GetScreenEffectByIndex(index);

        if (effect == SimulationParameters.Instance.GetScreenEffectByIndex(0))
            effect = null;

        Settings.Instance.CurrentScreenEffect.Value = effect;

        UpdateResetSaveButtonState();
    }

    private void OnUnsavedProgressWarningToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ShowUnsavedProgressWarning.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void BuildInputRebindControls()
    {
        inputBindingEditor.InitGroups();
    }

    private void ClearInputRebindingControls()
    {
        inputBindingEditor.ClearGroups();
    }

    private void OnOpenScreenshotFolder()
    {
        GUICommon.Instance.PlayButtonPressSound();

        if (!FolderHelpers.OpenFolder(Constants.SCREENSHOT_FOLDER))
            screenshotDirectoryWarningBox.PopupCenteredShrink();
    }

    private void OnCustomUsernameEnabledToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.CustomUsernameEnabled.Value = pressed;
        customUsername.Editable = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnCustomUsernameTextChanged(string text)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        if (text.Equals(Settings.EnvironmentUserName, StringComparison.CurrentCulture))
        {
            Settings.Instance.CustomUsername.Value = null;
        }
        else
        {
            Settings.Instance.CustomUsername.Value = text;
        }

        UpdateResetSaveButtonState();
    }

    private void OnWebFeedsEnabledToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ThriveNewsFeedEnabled.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnPatchNotesEnabledToggled(bool pressed)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.ShowNewPatchNotes.Value = pressed;

        UpdateResetSaveButtonState();
    }

    private void OnAudioOutputDeviceSettingSelected(int item)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.SelectedAudioOutputDevice.Value = AudioOutputDevices[item];

        Settings.Instance.ApplyAudioOutputDeviceSettings();
        UpdateResetSaveButtonState();
    }

    private void OnLanguageSettingSelected(int item)
    {
        if (isProgrammaticControlUpdateInProgress)
            return;

        Settings.Instance.SelectedLanguage.Value = Languages[item];
        resetLanguageButton.Visible = true;

        Settings.Instance.ApplyLanguageSettings();
        UpdateResetSaveButtonState();
        UpdateCurrentLanguageProgress();
    }

    private void OnResetLanguagePressed()
    {
        Settings.Instance.SelectedLanguage.Value = null;
        resetLanguageButton.Visible = false;

        Settings.Instance.ApplyLanguageSettings();
        UpdateSelectedLanguage(Settings.Instance);
        UpdateResetSaveButtonState();
        UpdateCurrentLanguageProgress();
    }

    private void OnTranslationSitePressed()
    {
        GUICommon.Instance.PlayButtonPressSound();
        OS.ShellOpen("https://translate.revolutionarygamesstudio.com/engage/thrive/");
    }

    private void UpdateSelectedAudioOutputDevice(Settings settings)
    {
        audioOutputDeviceSelection.Selected = AudioOutputDevices.IndexOf(settings.SelectedAudioOutputDevice.Value ??
            Constants.DEFAULT_AUDIO_OUTPUT_DEVICE_NAME);
    }

    private void UpdateSelectedLanguage(Settings settings)
    {
        languageSelection.Selected = Languages.IndexOf(settings.SelectedLanguage.Value ?? Settings.DefaultLanguage);
    }

    private void OnLogButtonPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();
        FolderHelpers.OpenFolder(Constants.LOGS_FOLDER);
    }

    private void OnResetDismissedPopups()
    {
        GUICommon.Instance.PlayButtonPressSound();
        Settings.Instance.PermanentlyDismissedNotices.Value = new HashSet<DismissibleNotice>();

        UpdateResetSaveButtonState();
        UpdateDismissedNoticeCount();
    }

    private void OnResetShownTutorials()
    {
        GUICommon.Instance.PlayButtonPressSound();

        GD.Print("Clearing all seen tutorials");
        AlreadySeenTutorials.ResetAllSeenTutorials();
    }

    private void OnOpenPatchNotesPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        patchNotesDisplayer.ShowLatest();
        patchNotesBox.PopupCenteredShrink();
    }

    private void ResetAchievementsPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();
        confirmAchievementsReset.PopupCenteredShrink();
    }

    private void ConfirmResetAchievements()
    {
        GUICommon.Instance.PlayButtonPressSound();

        GD.Print("PLAYER REQUESTED ACHIEVEMENT RESET!");

        AchievementsManager.Instance.Reset();
    }

    private record DisplayInfo(int Id, LocalizedString Name);
}
