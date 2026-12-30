namespace Planter.States;

/// <summary>
/// The functor/arity index key a <see cref="State"/> buckets facts under. Internal: hosts never
/// construct or observe a key directly, only through <see cref="State"/>'s public surface.
/// </summary>
internal readonly record struct FunctorKey(string Functor, int Arity);