using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

[Route(MandantRoute + "/personen")]
public sealed class PersonenController(IStammdatenService store) : StammdatenController<Person, PersonData>(store);
