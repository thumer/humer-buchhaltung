using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

[Route(MandantRoute + "/bankkonten")]
public sealed class BankkontenController(IStammdatenService store) : StammdatenController<Bankkonto, BankkontoData>(store);
