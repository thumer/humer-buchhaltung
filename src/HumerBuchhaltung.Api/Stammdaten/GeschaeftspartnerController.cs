using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

[Route(MandantRoute + "/geschaeftspartner")]
public sealed class GeschaeftspartnerController(IStammdatenService store) : StammdatenController<Geschaeftspartner, GeschaeftspartnerData>(store);
