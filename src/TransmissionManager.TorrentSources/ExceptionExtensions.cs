using System.IO.Compression;

namespace System;

internal static class ExceptionExtensions
{
    private static readonly string? _brotliAssemblyName = typeof(BrotliStream).Assembly.GetName().Name;

    /// <remarks>
    /// Decoders report content they cannot decode as <see cref="InvalidDataException"/>, except
    /// <see cref="BrotliStream"/>, which throws a bare <see cref="InvalidOperationException"/> that only
    /// the assembly that threw it tells apart from any other.
    /// </remarks>
    public static bool IsUndecodableContent(this Exception exception)
    {
        return exception is InvalidDataException
            || (exception.GetType() == typeof(InvalidOperationException) && exception.Source == _brotliAssemblyName);
    }
}
