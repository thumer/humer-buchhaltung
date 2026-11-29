using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

[Route(MandantRoute + "/kategorien")]
public sealed class KategorienController(IStammdatenService store) : StammdatenController<Kategorie, KategorieData>(store);
