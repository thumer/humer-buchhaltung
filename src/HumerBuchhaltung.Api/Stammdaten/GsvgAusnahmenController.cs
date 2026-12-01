using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>The periods of the exemption from the GSVG pension and health insurance (§ 4 Abs. 1 Z 7 GSVG).</summary>
[Route(MandantRoute + "/gsvg-ausnahmen")]
public sealed class GsvgAusnahmenController(IStammdatenService store) : StammdatenController<GsvgAusnahme, GsvgAusnahmeData>(store);
