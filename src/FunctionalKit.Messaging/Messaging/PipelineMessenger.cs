namespace FunctionalKit.Core.Messaging;

/// <summary>
/// Kept for source compatibility. <see cref="Messenger"/> now runs pipeline behaviors itself.
/// </summary>
[Obsolete("Messenger now runs pipeline behaviors. Use Messenger (or resolve IMessenger) instead.")]
public class PipelineMessenger : Messenger
{
    public PipelineMessenger(IServiceProvider serviceProvider) : base(serviceProvider)
    {
    }
}
