/// <summary>
///   An input receiver that can be temporarily inactive, for example, a hidden editor tab. Key presses are not given
///   to input attributes whose receivers are all inactive, so the attributes can't consume inputs that are meant for
///   other receivers.
/// </summary>
/// <remarks>
///   <para>
///     This is needed especially for <see cref="RunOnAxisAttribute"/> and <see cref="RunOnKeyAttribute"/> based
///     inputs, as they consume key presses before the receiving method is called, so the method can't reject the
///     input itself.
///   </para>
/// </remarks>
public interface IConditionalInputReceiver
{
    /// <summary>
    ///   True when this receiver currently wants key presses. Key releases are always delivered.
    /// </summary>
    public bool ReceivesKeyPresses { get; }
}
