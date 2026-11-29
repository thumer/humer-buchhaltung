using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

[Route(MandantRoute + "/standorte")]
public sealed class StandorteController(IStammdatenService store) : StammdatenController<Standort, StandortData>(store);
