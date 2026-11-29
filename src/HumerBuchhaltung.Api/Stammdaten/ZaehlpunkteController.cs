using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

[Route(MandantRoute + "/zaehlpunkte")]
public sealed class ZaehlpunkteController(IStammdatenService store) : StammdatenController<Zaehlpunkt, ZaehlpunktData>(store);
