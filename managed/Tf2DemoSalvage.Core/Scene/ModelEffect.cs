namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One effect a model's own key values list, which `C_BaseAnimating::DelayedInitModelEffects` starts on an entity that has it (B1026).</summary>
/// <param name="System">`name`.</param>
/// <param name="AttachType">`attachment_type`, by the name `GetAttachTypeFromString` knows it by.</param>
/// <param name="Attachment">`attachment_point`: a name, or a number.</param>
public readonly record struct ModelEffect(string System, string AttachType, string Attachment);
