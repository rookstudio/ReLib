using System.Runtime.CompilerServices;

// Resolution internals are consumed by the ReLib facade (composition root)
// and constructed directly by the resolution tests.
[assembly: InternalsVisibleTo("ReLib")]
[assembly: InternalsVisibleTo("ReLib.Meta.Resolution.Tests")]
