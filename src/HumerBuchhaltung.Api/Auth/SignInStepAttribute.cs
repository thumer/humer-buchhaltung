namespace HumerBuchhaltung.Api.Auth;

/// <summary>
/// Marks a controller whose actions are steps of signing in with an account: password and code,
/// password link, setting up the second factor, signing in with a passkey. Demo mode signs
/// everyone in automatically and has none of them (<see cref="SignInSteps.RemoveSignInSteps"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class SignInStepAttribute : Attribute;
