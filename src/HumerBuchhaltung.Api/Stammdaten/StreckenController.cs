using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Fahrten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>The saved routes of the Fahrtenliste: master data like any other.</summary>
[Route(MandantRoute + "/strecken")]
public sealed class StreckenController(IStammdatenService store) : StammdatenController<Strecke, StreckeData>(store);
