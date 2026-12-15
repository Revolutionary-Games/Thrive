using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using BitOperations = System.Numerics.BitOperations;

/// <summary>
///   A handler for inputs. Listens for inputs and notifies the input attributes.
/// </summary>
/// <remarks>
///   <para>
///     This is an AutoLoad class.
///   </para>
/// </remarks>
[GodotAutoload]
public partial class InputManager : Node
{
    private static readonly Dictionary<string, bool> CheckedInputActionNames = new();

    private static InputManager? staticInstance;

    private readonly List<WeakReference> destroyedListeners = new();

    private readonly Dictionary<int, float> controllerAxisDeadzones = new();

    /// <summary>
    ///   Used to send just one 0 event for a controller axis that is released and goes into the deadzone
    /// </summary>
    private readonly Dictionary<int, bool> deadzonedControllerAxes = new();

    private readonly List<WeakReference> temporaryItemsToDelete = new();

    private readonly Dictionary<StringName,
        List<(InputEventWithModifiers Event, KeyModifierMask Modifiers, int Count)>> modifiedBindings = new();

    /// <summary>
    ///   A list of all loaded attributes
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is sorted based on priority, so if Dictionary doesn't keep key order this will break.
    ///   </para>
    /// </remarks>
    private Dictionary<InputAttribute, List<WeakReference>> attributes = new();

    /// <summary>
    ///   The last used input method by the player
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     TODO: does this need to default to controller in some cases?
    ///   </para>
    /// </remarks>
    private ActiveInputMethod usedInputMethod = ActiveInputMethod.Keyboard;

    private double inputChangeDelay;
    private bool queuedInputChange;

    private double timeSinceExpiredClear;

    /// <summary>
    ///   Used to detect when the used controller
    /// </summary>
    private int? lastUsedControllerId;

    /// <summary>
    ///   Used to detect when controller name changes to check if we should swap the used controller type variable
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     TODO: is this better than just detecting the last connected controller type?
    ///   </para>
    /// </remarks>
    private string? lastUsedControllerName;

    /// <summary>
    ///   Instance ID of the last key press event an attribute blocked by a pause took. Used to give a press to only
    ///   one blocked attribute across the handled and unhandled input phases.
    /// </summary>
    private ulong blockedPressEventId;

    public InputManager()
    {
        staticInstance = this;

        if (Engine.IsEditorHint())
            return;

        LoadAttributes(new[] { Assembly.GetExecutingAssembly() });

        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>
    ///   Set to true when a rebinding is being performed, used to discard input
    /// </summary>
    public static bool PerformingRebind { get; set; }

    public static Vector2 WindowSizeForInputs { get; private set; }

    /// <summary>
    ///   Adds the instance to the list of objects receiving input.
    /// </summary>
    /// <param name="instance">The instance to add</param>
    public static void RegisterReceiver(object instance)
    {
        if (staticInstance == null)
            throw new InstanceNotLoadedYetException();

        bool registered = false;

        var reference = new WeakReference(instance);

        // Find all attributes where the associated method's class matches the instances class
        // TODO: check if there is some alternative faster approach to registering instances
        foreach (var inputAttribute in staticInstance
                     .attributes
                     .Where(p => p.Key.Method?.DeclaringType?.IsInstanceOfType(instance) == true))
        {
            if (inputAttribute.Value.Any(i => i.Target == instance))
                throw new InvalidOperationException("instance is already registered: " + instance.GetType().Name);

            inputAttribute.Value.Add(reference);
            registered = true;
        }

        if (!registered)
        {
            if (instance.GetType().GetCustomAttribute<IgnoreNoMethodsTakingInputAttribute>() != null)
                return;

            if (Engine.IsEditorHint())
                return;

            GD.PrintErr("Object registered to receive input, but it has no input attributes on its methods (type: ",
                instance.GetType().Name, ")");
        }
    }

    /// <summary>
    ///   Removes the given instance from receiving input.
    /// </summary>
    /// <param name="instance">The instance to remove</param>
    public static void UnregisterReceiver(object instance)
    {
        if (staticInstance == null)
            throw new InstanceNotLoadedYetException();

        int removed = 0;

        var removeList = staticInstance.temporaryItemsToDelete;

        foreach (var attribute in staticInstance.attributes)
        {
            foreach (var weakReference in attribute.Value)
            {
                if (!weakReference.IsAlive)
                {
                    removeList.Add(weakReference);
                    continue;
                }

                var target = weakReference.Target;

                if (target == null || target.Equals(instance))
                {
                    removeList.Add(weakReference);
                }
            }

            if (removeList.Count > 0)
            {
                foreach (var toRemove in removeList)
                {
                    attribute.Value.Remove(toRemove);
                }

                removed += removeList.Count;

                removeList.Clear();
            }

            staticInstance.temporaryItemsToDelete.Clear();
        }

        if (removed < 1)
        {
            if (instance.GetType().GetCustomAttribute<IgnoreNoMethodsTakingInputAttribute>() != null)
                return;

            GD.PrintErr("Found no instances to unregister input receiving from (unregistering object of type: ",
                instance.GetType().Name, ")");
        }
    }

    /// <summary>
    ///   Used for resetting various InputAttributes to their default states when window focus is lost as key up
    ///   notifications won't be received when unfocused.
    /// </summary>
    public static void OnFocusLost()
    {
        if (staticInstance == null)
            throw new InstanceNotLoadedYetException();

        foreach (var attribute in staticInstance.attributes)
            attribute.Key.FocusLost();
    }

    /// <summary>
    ///   Used for Controls to forward mouse events to the InputManager,
    ///   as Controls swallow the MouseEvents if MouseFilter != Ignore.
    /// </summary>
    /// <param name="inputEvent">The event the user fired</param>
    public static void ForwardInput(InputEvent inputEvent)
    {
        if (staticInstance == null)
            throw new InstanceNotLoadedYetException();

        staticInstance._UnhandledInput(inputEvent);
    }

    /// <summary>
    ///   Always converts an input event to an input method type
    /// </summary>
    /// <param name="event">The event to look at and make the determination</param>
    /// <returns>The detected input type or the default value</returns>
    public static ActiveInputMethod InputMethodFromInput(InputEvent @event)
    {
        if (@event is InputEventJoypadButton or InputEventJoypadMotion)
        {
            return ActiveInputMethod.Controller;
        }

        // Everything that isn't a controller is currently a keyboard
        return ActiveInputMethod.Keyboard;
    }

    /// <summary>
    ///   Checks if something is a valid Thrive input action name. This is preferable to <c>InputMap.HasAction</c> as
    ///   this caches the results.
    /// </summary>
    /// <param name="potentialActionName">Action name to check, for example <c>"g_move_forward"</c></param>
    /// <returns>True if valid</returns>
    public static bool IsValidInputAction(string potentialActionName)
    {
        if (CheckedInputActionNames.TryGetValue(potentialActionName, out var result))
            return result;

        result = InputMap.HasAction(potentialActionName);
        CheckedInputActionNames[potentialActionName] = result;

        return result;
    }

    public override void _Ready()
    {
        base._Ready();

        if (Engine.IsEditorHint())
            return;

        PauseManager.Instance.Resumed += OnPauseResumed;
        InputDataList.InputsRemapped += RefreshModifiedKeyBindings;
        RefreshModifiedKeyBindings(this, EventArgs.Empty);

        Input.Singleton.Connect(Input.SignalName.JoyConnectionChanged,
            new Callable(this, nameof(OnConnectedControllersChanged)));

        DoPostLoad();

        try
        {
            // Detect initial controllers
            var controllers = Input.GetConnectedJoypads();

            if (controllers.Count > 0)
            {
                // Apply button style from initial controller

                int controllerId = controllers[0];
                lastUsedControllerName = Input.GetJoyName(controllerId);
                lastUsedControllerId = controllerId;

                GD.Print("First connected controller is: ", lastUsedControllerName);
            }

            // Apply button prompt types anyway even if there's no plugged in controller
            ApplyInputPromptTypes();
        }
        catch (Exception e)
        {
            GD.PrintErr("Startup controller style applying failed: ", e);
        }

        Settings.Instance.ControllerPromptType.OnChanged += _ => ApplyInputPromptTypes();
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        if (!Engine.IsEditorHint())
        {
            PauseManager.Instance.Resumed -= OnPauseResumed;
            InputDataList.InputsRemapped -= RefreshModifiedKeyBindings;
        }

        if (staticInstance == this)
            staticInstance = null;
    }

    /// <summary>
    ///   Calls OnProcess on input attributes that are active in the current pause state
    /// </summary>
    /// <param name="delta">The time since the last _Process call</param>
    public override void _Process(double delta)
    {
        if (staticInstance == null)
            throw new InstanceNotLoadedYetException();

        if (inputChangeDelay > 0)
        {
            inputChangeDelay -= delta;

            if (inputChangeDelay <= 0)
            {
                inputChangeDelay = 0;

                if (queuedInputChange)
                    ApplyInputPromptTypes();
            }
        }

        timeSinceExpiredClear += delta;
        if (timeSinceExpiredClear > 1)
        {
            timeSinceExpiredClear = 0;
            ClearExpiredReferences();
        }

        var paused = PauseManager.Instance.Paused;

        foreach (var attribute in attributes.Keys)
        {
            if (attribute.RunWhilePaused || !paused)
                attribute.OnProcess(delta);
        }
    }

    public override void _Notification(int what)
    {
        // If the window goes out of focus, we don't receive the key released events
        // We reset our held down keys if the player tabs out while pressing a key
        if (what == NotificationWMWindowFocusOut)
        {
            OnFocusLost();
        }
    }

    /// <summary>
    ///   Calls the OnInput methods of the attributes where ActivationType is Input.
    ///   Ignores InputEventMouseMotion events.
    ///   Sets the input as consumed, if it was consumed.
    /// </summary>
    /// <param name="event">The event the user fired</param>
    public override void _Input(InputEvent @event)
    {
        if (PerformingRebind)
            return;

        if (FocusedTextInputShouldHandle(@event))
            return;

        OnInput(false, @event);
    }

    /// <summary>
    ///   Calls the OnInput methods of the attributes where ActivationType is UnhandledInput.
    ///   Ignores InputEventMouseMotion events.
    ///   Sets the input as consumed, if it was consumed.
    /// </summary>
    /// <param name="event">The event the user fired</param>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (PerformingRebind)
            return;

        OnInput(true, @event);
    }

    internal static bool CallMethod(InputAttribute attribute, bool warnIfTriesToConsume, object[] parameters)
    {
        var method = attribute.Method;

        // Do nothing if no method is associated
        // TODO: it would be safer against mistakes to make it so that only specific attributes can have null method
        if (method == null)
            return true;

        // Blocked attributes only track input state. As the method can't be asked if it would consume the input,
        // the input is assumed to be consumed to keep the routing between blocked attributes predictable.
        if (attribute.InputBlocked)
            return true;

        if (staticInstance == null)
            throw new InstanceNotLoadedYetException();

        var result = false;

        if (method.IsStatic)
        {
            // Call the method without an instance if it's static
            var invokeResult = method.Invoke(null, parameters);

            if (invokeResult is bool asBool)
            {
                result = asBool;

                if (warnIfTriesToConsume)
                    PrintConsumeAttemptDelayedError(method);
            }
            else
            {
                result = true;
            }
        }
        else
        {
            var destroyed = staticInstance.destroyedListeners;

            var instances = staticInstance.attributes[attribute];

            // Call the method for each instance
            foreach (var instance in instances)
            {
                if (!instance.IsAlive)
                {
                    // if the WeakReference is no longer valid
                    destroyed.Add(instance);
                    continue;
                }

                bool thisInstanceResult;
                object? invokeResult;

                try
                {
                    invokeResult = method.Invoke(instance.Target, parameters);
                }
                catch (TargetInvocationException e)
                {
                    if (e.InnerException is ObjectDisposedException)
                    {
                        GD.PrintErr("A disposed object is still registered for input: ", e.InnerException);
                    }
                    else
                    {
                        GD.PrintErr("Failed to perform input method invoke: ", e);
                        LogInterceptor.ForwardCaughtError(e);
                    }

                    destroyed.Add(instance);
                    continue;
                }
                catch (ArgumentException e)
                {
                    GD.PrintErr("Failed to perform input method invoke due to parameter conversion: ", e);
                    GD.PrintErr($"Target method failed to invoke is: {method.DeclaringType?.FullName}.{method.Name}");
                    LogInterceptor.ForwardCaughtError(e);

                    // Is probably good to put this here to ensure the error doesn't get printed infinitely
                    destroyed.Add(instance);
                    continue;
                }

                if (invokeResult is bool asBool)
                {
                    thisInstanceResult = asBool;

                    if (warnIfTriesToConsume)
                        PrintConsumeAttemptDelayedError(method);
                }
                else
                {
                    thisInstanceResult = true;
                }

                if (thisInstanceResult)
                {
                    result = true;
                }
            }

            if (destroyed.Count > 0)
            {
                foreach (var destroyedListener in destroyed)
                {
                    instances.Remove(destroyedListener);
                }

                destroyed.Clear();
            }
        }

        return result;
    }

    internal static (KeyModifierMask Modifiers, int Count) GetMatchingModifiers(StringName action,
        InputEventWithModifiers input, KeyModifierMask modifiers)
    {
        if (modifiers == 0 || staticInstance == null ||
            !staticInstance.modifiedBindings.TryGetValue(action, out var bindings))
        {
            return default;
        }

        (KeyModifierMask Modifiers, int Count) match = default;
        foreach (var binding in bindings)
        {
            // A binding requiring a subset of the held modifiers still matches the press in Godot.
            if (binding.Count > match.Count && (modifiers & binding.Modifiers) == binding.Modifiers &&
                (binding.Event.Device == -1 || binding.Event.Device == input.Device) &&
                binding.Event.IsMatch(input, false))
            {
                match = (binding.Modifiers, binding.Count);
            }
        }

        return match;
    }

    /// <summary>
    ///   Checks if any of the listeners would currently accept a key press
    /// </summary>
    /// <param name="listeners">The listener instances of an input attribute</param>
    /// <returns>
    ///   True if there's at least one listener that is not an inactive <see cref="IConditionalInputReceiver"/>
    /// </returns>
    private static bool HasListenerReceivingKeyPresses(List<WeakReference> listeners)
    {
        foreach (var listener in listeners)
        {
            var target = listener.Target;

            // Dead references are only removed by CallMethod, so they are counted as listeners here as before
            if (target is not IConditionalInputReceiver conditionalReceiver || conditionalReceiver.ReceivesKeyPresses)
                return true;
        }

        return false;
    }

    /// <summary>
    ///   Gives an input event to an attribute that is blocked by the pause, so that it can update its input state
    /// </summary>
    /// <returns>True if the attribute would have consumed the input</returns>
    private static bool OnBlockedInput(InputAttribute attribute, InputEvent @event, KeyModifierMask modifiers,
        int modifierCount)
    {
        attribute.SetInputBlocked(true);

        try
        {
            return attribute.OnInput(@event, modifiers, modifierCount);
        }
        finally
        {
            attribute.SetInputBlocked(false);
        }
    }

    private static void PrintConsumeAttemptDelayedError(MethodBase method)
    {
        GD.PrintErr("A method with delayed call from input manager tried to control input consuming: ",
            method.DeclaringType?.Name ?? "global", ".", method.Name);
    }

    private bool FocusedTextInputShouldHandle(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true } keyEvent)
            return false;

        if (keyEvent.Unicode < ' ')
            return false;

        // Let focused text fields handle printable keys first, so layout-specific typing is not consumed as a shortcut.
        // See: https://github.com/Revolutionary-Games/Thrive/issues/3031
        return GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit;
    }

    /// <summary>
    ///   Performs post load actions for inputs. For example some inputs need to listen for settings changes
    /// </summary>
    private void DoPostLoad()
    {
        LoadControllerDeadzones();

        Settings.Instance.ControllerAxisDeadzoneAxes.OnChanged += _ => LoadControllerDeadzones();

        GetTree().Root.Connect(Viewport.SignalName.SizeChanged, new Callable(this, nameof(OnWindowSizeChanged)));
        UpdateWindowSizeForInputs();

        foreach (var attribute in attributes)
        {
            attribute.Key.OnPostLoad();
        }
    }

    private void OnWindowSizeChanged()
    {
        UpdateWindowSizeForInputs();

        foreach (var attribute in attributes)
        {
            attribute.Key.OnWindowSizeChanged();
        }
    }

    private void UpdateWindowSizeForInputs()
    {
        if (Settings.Instance.InputWindowSizeIsLogicalSize.Value)
        {
            WindowSizeForInputs = LoadingScreen.Instance.LogicalDrawingAreaSize;
        }
        else
        {
            WindowSizeForInputs = DisplayServer.WindowGetSize().AsFloats() * DisplayServer.ScreenGetScale();
        }
    }

    private void OnInput(bool unhandledInput, InputEvent @event)
    {
        var pauseManager = PauseManager.Instance;
        bool wasPaused = pauseManager.Paused;

        UpdateUsedInputMethodType(@event);

        bool isDown = false;

        // For now let's always assume mouse motion is not a "down" action
        if (@event is not InputEventMouseMotion)
        {
            if (@event is InputEventJoypadMotion joypadMotion)
            {
                // Apply controller axis deadzone
                var motionAxis = (int)(joypadMotion.Axis - JoyAxis.LeftX);
                controllerAxisDeadzones.TryGetValue(motionAxis, out float deadzone);

                if (Math.Abs(joypadMotion.AxisValue) < deadzone)
                {
                    deadzonedControllerAxes.TryGetValue(motionAxis, out var deadzoned);

                    if (deadzoned)
                    {
                        // Already sent out the deadzone event for this input, don't send again until it changes
                        return;
                    }

                    joypadMotion.AxisValue = 0;
                    deadzonedControllerAxes[motionAxis] = true;
                }
                else
                {
                    deadzonedControllerAxes[motionAxis] = false;
                }

                // TODO: implement maximum value scaling for controller axes (if needed)
            }

            isDown = @event.IsPressed();
        }

        var input = isDown ? @event as InputEventWithModifiers : null;
        var modifiers = input != null ? input.GetModifiersMask() : 0;
        int highestModifierCount = 0;
        Span<int> modifierCounts = modifiers != 0 ? stackalloc int[attributes.Count] : default;

        if (input != null && !modifierCounts.IsEmpty)
        {
            int index = 0;
            foreach (var attribute in attributes.Keys)
            {
                int count = attribute.GetMatchingModifierCount(input, modifiers);
                modifierCounts[index++] = count;
                highestModifierCount = Math.Max(highestModifierCount, count);
            }
        }

        bool handled = false;

        // Blocked attributes only track state. A press one of them takes is not given to other blocked attributes
        // (like it wouldn't be without a pause), but it still continues to the active attributes and the GUI as
        // a blocked attribute must not change how the game works while paused. The event is remembered so that the
        // other input phase (handled / unhandled) also doesn't give it to a second blocked attribute.
        bool blockedTookPress = isDown && blockedPressEventId != 0 && @event.GetInstanceId() == blockedPressEventId;

        // The attributes are already ordered by explicit priority within each modifier count.
        for (int modifierCount = highestModifierCount; modifierCount >= 0; --modifierCount)
        {
            int index = 0;
            foreach (var entry in attributes)
            {
                if (!modifierCounts.IsEmpty && modifierCounts[index++] != modifierCount)
                    continue;

                var attribute = entry.Key;

                // An earlier handler may change the pause state while dispatching this event
                bool blocked = !attribute.RunWhilePaused && (wasPaused || pauseManager.Paused);

                if (blocked && blockedTookPress)
                    continue;

                // Skip instance methods that have no active listener objects (if this is a key down)
                // TODO: only CallMethod currently removes the invalid references from the list so the object might be
                // dead already and we don't know that yet
                // TODO: for efficiency causing a removed listener to trigger the key up once before being
                // unregistered would be optimal
                if (isDown && attribute.Method?.IsStatic != true && !HasListenerReceivingKeyPresses(entry.Value))
                    continue;

                // Active attributes also receive consumed releases so a key can't get stuck in the down state
                if (!unhandledInput && attribute.OnlyUnhandled && isDown)
                    continue;

                if (blocked)
                {
                    if (OnBlockedInput(attribute, @event, modifiers, modifierCount) && isDown)
                    {
                        blockedTookPress = true;
                        blockedPressEventId = @event.GetInstanceId();
                    }

                    continue;
                }

                if (attribute.OnInput(@event, modifiers, modifierCount))
                {
                    handled = true;

                    // Key releases are passed along to all input listeners, key down is passed to only the first one
                    // that consumes it
                    if (isDown)
                    {
                        GetViewport().SetInputAsHandled();
                        return;
                    }
                }
            }
        }

        // Define input as consumed to Godot if something reacted to it
        if (handled)
            GetViewport().SetInputAsHandled();
    }

    private void RefreshModifiedKeyBindings(object? sender, EventArgs args)
    {
        modifiedBindings.Clear();

        foreach (var action in InputMap.GetActions())
        {
            foreach (var binding in InputMap.ActionGetEvents(action))
            {
                if (binding is not (InputEventWithModifiers input and (InputEventKey or InputEventMouseButton)))
                {
                    continue;
                }

                var modifiers = input.GetModifiersMask();
                if (modifiers == 0)
                    continue;

                if (!modifiedBindings.TryGetValue(action, out var actionBindings))
                {
                    actionBindings = new List<(InputEventWithModifiers Event, KeyModifierMask Modifiers, int Count)>();
                    modifiedBindings.Add(action, actionBindings);
                }

                actionBindings.Add((input, modifiers, BitOperations.PopCount((ulong)modifiers)));
            }
        }
    }

    private void OnPauseResumed()
    {
        blockedPressEventId = 0;

        // Attributes blocked by the pause saw the key events, so held keys continue to work, but anything buffered
        // for the skipped callbacks needs to be handled
        foreach (var attribute in attributes.Keys)
        {
            if (!attribute.RunWhilePaused)
                attribute.OnUnblockedAfterPause();
        }
    }

    private void UpdateUsedInputMethodType(InputEvent @event)
    {
        ActiveInputMethod? wantedInputMethod = null;
        int? joypadId = null;

        // TODO: should mouse buttons switch the input method or not? In case a user needs to click something to get
        // past something
        if (@event is InputEventKey /* or InputEventMouseButton */)
        {
            wantedInputMethod = ActiveInputMethod.Keyboard;
        }
        else if (@event is InputEventJoypadButton joypadButton)
        {
            if (joypadButton.Device == -1)
            {
                // Emulated mouse
            }
            else
            {
                joypadId = joypadButton.Device;
                wantedInputMethod = ActiveInputMethod.Controller;
            }
        }

        // Exit if we don't know what mode we want to be in
        if (wantedInputMethod == null)
            return;

        // or we are already in the right mode (and also controller mode is right)
        if (wantedInputMethod.Value == usedInputMethod)
        {
            if (usedInputMethod != ActiveInputMethod.Controller || lastUsedControllerId == joypadId)
                return;
        }

        // Skip changing input method if the input is an action that shouldn't change input type
        foreach (var nonChangingMethod in Constants.ActionsThatDoNotChangeInputMethod)
        {
            if (@event.IsAction(nonChangingMethod))
                return;
        }

        usedInputMethod = wantedInputMethod.Value;

        if (joypadId != null)
        {
            if (lastUsedControllerId != joypadId)
            {
                // Used controller changed
                lastUsedControllerId = joypadId;

                lastUsedControllerName = Input.GetJoyName(lastUsedControllerId.Value);
                GD.Print("Controller name is now: ", lastUsedControllerName);
            }
        }

        // This delay prevents the icons from changing each frame if multiple input types are firing at the same time
        // TODO: it would probably be nice to gradually increase this delay when rapid changes are detected
        if (inputChangeDelay > 0)
        {
            queuedInputChange = true;
        }
        else
        {
            ApplyInputPromptTypes();
        }

        inputChangeDelay = Constants.MINIMUM_DELAY_BETWEEN_INPUT_TYPE_CHANGE;
    }

    private void ApplyInputPromptTypes()
    {
        var settingsControllerValue = Settings.Instance.ControllerPromptType.Value;

        if (settingsControllerValue != ControllerType.Automatic)
        {
            KeyPromptHelper.ActiveControllerType = settingsControllerValue;
        }
        else if (lastUsedControllerName != null)
        {
            KeyPromptHelper.ActiveControllerType =
                ControllerTypeDetection.DetectControllerTypeFromName(lastUsedControllerName);
        }

        KeyPromptHelper.InputMethod = usedInputMethod;
        queuedInputChange = false;
    }

    private void OnConnectedControllersChanged(int device, bool connected)
    {
        // This connected signal doesn't seem to apply during startup, instead only when a controller is reconnected
        if (connected)
        {
            GD.Print($"Controller {device} connected");
        }
        else
        {
            GD.Print($"Controller {device} was disconnected");
        }

        lastUsedControllerId = null;
    }

    private void LoadControllerDeadzones()
    {
        var values = Settings.Instance.ControllerAxisDeadzoneAxes.Value;

        if (values.Count != (int)JoyAxis.Max)
        {
            GD.PrintErr("Mismatching number of controller axis deadzones. Expected: ", (int)JoyAxis.Max,
                " actually configured: ", values.Count);
        }

        controllerAxisDeadzones.Clear();

        for (int i = 0; i < values.Count; ++i)
        {
            controllerAxisDeadzones[i] = values[i];
        }
    }

    /// <summary>
    ///   Called every second using a timer
    /// </summary>
    private void ClearExpiredReferences()
    {
        foreach (var attributesValue in staticInstance!.attributes.Values)
            attributesValue.RemoveAll(p => !p.IsAlive);
    }

    /// <summary>
    ///   Searches the given assemblies for any InputAttributes, prepares them and adds them to the attributes list.
    /// </summary>
    /// <param name="assemblies">The assemblies to search through</param>
    private void LoadAttributes(IEnumerable<Assembly> assemblies)
    {
        attributes.Clear();

        var inputAttributeType = typeof(InputAttribute);

        foreach (var assembly in assemblies)
        {
            // foreach type in the specified assemblies
            foreach (var type in assembly.GetTypes())
            {
                // Skip abstract classes as those can't be instantiated and their methods will be detected for the
                // derived types
                if (type.IsAbstract || type.IsInterface)
                    continue;

                // foreach method in the classes
                foreach (var methodInfo in type.GetMethods())
                {
                    // Skip any method that doesn't need handling
                    if (!methodInfo.IsDefined(inputAttributeType, true))
                        continue;

                    // Check attributes (duplicate attributes that may be caused by finding duplicates through
                    // inheritance are skipped)
                    var inputAttributes =
                        ((InputAttribute[])methodInfo.GetCustomAttributes(inputAttributeType, true)).Distinct()
                        .ToArray();
                    if (inputAttributes.Length == 0)
                    {
                        GD.PrintErr("We found a method that has the input attribute but the list is empty");
                        continue;
                    }

                    // Get the RunOnAxisGroupAttribute if there is one
                    var runOnAxisGroupAttribute =
                        (RunOnAxisGroupAttribute?)inputAttributes.FirstOrDefault(p => p is RunOnAxisGroupAttribute);

                    foreach (var attribute in inputAttributes)
                    {
                        if (runOnAxisGroupAttribute != null && attribute is RunOnAxisAttribute axis)
                        {
                            // Add the axis to the AxisGroup
                            runOnAxisGroupAttribute.AddAxis(axis);
                        }
                        else
                        {
                            // Give the attribute a reference to the method it is placed on
                            attribute.Init(methodInfo);

                            // Add the attribute to the list of all attributes
                            attributes.Add(attribute, new List<WeakReference>());
                        }
                    }
                }
            }
        }

        // Sort the attributes based on priority
        attributes = attributes
            .OrderBy(p => p.Key, Comparer<InputAttribute>.Create((x, y) => y.Priority - x.Priority))
            .ToDictionary(p => p.Key, p => p.Value);
    }
}
