using System.Runtime.InteropServices;

namespace TransparentBrowser;

/// <summary>
/// Een onverwachte fout in één knop hoort niet al je open pagina's en onbewaarde werk mee te nemen.
/// Blijft het misgaan, of is het geheugen zelf niet meer te vertrouwen, dan stopt FreeW3 wel.
/// </summary>
public sealed class Stumble
{
    public const int Most = 3;
    public static readonly TimeSpan Within = TimeSpan.FromSeconds(20);
    private readonly Queue<DateTime> _times = new();

    public bool MayGoOn(Exception error, DateTime now)
    {
        if (Broken(error)) return false;
        while (_times.Count > 0 && now - _times.Peek() > Within) _times.Dequeue();
        _times.Enqueue(now);
        return _times.Count <= Most;
    }

    private static bool Broken(Exception? error) => error switch
    {
        null => false,
        OutOfMemoryException or AccessViolationException or StackOverflowException or SEHException or TypeInitializationException or BadImageFormatException => true,
        AggregateException all => all.InnerExceptions.Any(Broken),
        _ => Broken(error.InnerException)
    };
}
