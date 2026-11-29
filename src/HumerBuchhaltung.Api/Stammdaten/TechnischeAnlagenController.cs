using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

[Route(MandantRoute + "/anlagen")]
public sealed class TechnischeAnlagenController(IStammdatenService store) : StammdatenController<TechnischeAnlage, TechnischeAnlageData>(store);
