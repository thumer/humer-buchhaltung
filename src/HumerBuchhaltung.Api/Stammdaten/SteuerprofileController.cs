using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

[Route(MandantRoute + "/steuerprofile")]
public sealed class SteuerprofileController(IStammdatenService store) : StammdatenController<Steuerprofil, SteuerprofilData>(store);
