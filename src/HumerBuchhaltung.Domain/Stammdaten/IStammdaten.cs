using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Domain.Stammdaten;

/// <summary>
/// Master data of a Mandant: the things that are entered once and then referred to, such as
/// people, bank accounts, business partners or meters.
/// </summary>
public interface IStammdaten : IMandantOwned
{
    Guid Id { get; }

    /// <summary>What a person would call this record, for lists and the change log.</summary>
    string DisplayLabel { get; }

    /// <summary>Lists are ordered by this text; by default alphabetically by the label.</summary>
    string SortKey => DisplayLabel;
}

/// <summary>
/// One kind of master data together with the shape (<typeparamref name="TData"/>) in which it
/// is entered and shown. Lets every kind be listed, created, changed and deleted the same way.
/// </summary>
public interface IStammdaten<TSelf, TData> : IStammdaten
    where TSelf : class, IStammdaten<TSelf, TData>
{
    /// <summary>Checks an input. An empty list means it can be stored.</summary>
    static abstract IReadOnlyList<FieldError> Validate(TData data);

    /// <summary>The field whose value may exist only once per Mandant, if there is one.</summary>
    static virtual string? UniqueField => null;

    /// <summary>Other records the input points to; each must exist in the same Mandant.</summary>
    static abstract IReadOnlyList<Reference> References(TData data);

    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    static abstract TSelf Create(Guid id, Guid mandantId, TData data);

    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    void Apply(TData data);

    TData ToData();
}
