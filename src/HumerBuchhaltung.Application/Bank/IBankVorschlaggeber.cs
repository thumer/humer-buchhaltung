using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Application.Bank;

/// <summary>
/// What a proposer gets to work with: the open Buchungen that lines could pay, the partners with their IBANs, the learned
/// rules, and every line of the account (to find the one a returned payment reverses). <see cref="Gepaart"/> are lines that
/// are part of a returned payment already.
/// </summary>
public sealed record BankVorschlagGrundlagen(
    IReadOnlyList<AbgleichBuchung> Buchungen,
    IReadOnlyList<AbgleichPartner> Partner,
    IReadOnlyList<Bankregel> Regeln,
    IReadOnlyList<AbgleichZeile> Zeilen,
    IReadOnlySet<Guid> Gepaart);

/// <summary>
/// A proposal for one line, as a proposer makes it; the service adds names and sentences. <see cref="PartnerId"/>,
/// <see cref="KategorieId"/> and <see cref="BuchungArt"/> prepare a new Buchung (<see cref="BankVorschlagArt.NeueBuchung"/>);
/// <see cref="KategorieId"/> is the one of a learned rule. <see cref="Kontoabschluss"/>: the bank wrote the line on its own
/// (a fee, interest, KESt); the Kategorie then comes only from what clearly fits such a line.
/// </summary>
public sealed record BankVorschlag(
    BankVorschlagArt Art,
    int Punkte,
    bool Eindeutig,
    IReadOnlyList<KandidatPosten> Posten,
    IReadOnlyList<Begruendung> Gruende,
    Guid? RueckbuchungZuId = null,
    KeinGeschaeftsfallGrund? Grund = null,
    Guid? PartnerId = null,
    Guid? KategorieId = null,
    BuchungArt? BuchungArt = null,
    KontoabschlussArt? Kontoabschluss = null);

/// <summary>
/// Proposes what open bank lines are (requirement D-02 prepared). The only proposer now is the fixed rules of the Fachkern
/// (<see cref="Bankabgleich"/> and the learned <see cref="Bankregel"/>); an assistant can join later as a further one beside
/// them. A proposer never assigns, books or stores anything: the service shows its proposals, a person confirms.
/// </summary>
public interface IBankVorschlaggeber
{
    /// <summary>Shown with each proposal („Regel“).</summary>
    string Quelle { get; }

    /// <summary>The proposals per line (by its ID), best first; a line without proposal may be left out.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<BankVorschlag>>> VorschlagenAsync(
        IReadOnlyList<AbgleichZeile> zeilen,
        BankVorschlagGrundlagen grundlagen,
        CancellationToken cancellationToken);
}
