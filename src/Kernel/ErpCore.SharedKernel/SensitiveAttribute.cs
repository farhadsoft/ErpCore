namespace ErpCore.SharedKernel;

/// <summary>
/// Marks a property whose value must never reach the audit trail: the audit records <c>***</c> instead of the old and new value.
/// Passwords, hashes, security stamps and tokens carry it.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class SensitiveAttribute : Attribute;
