namespace ErpCore.Infrastructure.Configuration;

/// <summary>
/// A required deployment setting is missing or unusable. The composition root catches it and writes the message as one line before
/// exiting with code 1: the operator can fix it in the environment, so a stack trace would only hide the instruction.
/// </summary>
public sealed class ConfigurationErrorException(string message, Exception? inner = null) : Exception(message, inner);
