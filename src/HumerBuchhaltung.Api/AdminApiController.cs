using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Api.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api;

/// <summary>
/// Base of every controller for administrators. The policy alone trusts the administrator right
/// in the session, which can be a few minutes old; <see cref="ActiveAdminFilter"/> checks it
/// against the database on every request. Both belong together, so they are set here once and
/// a controller cannot carry only half of the protection.
/// </summary>
[Authorize(Policy = AuthPolicies.Admin)]
[TypeFilter<ActiveAdminFilter>]
public abstract class AdminApiController : ApiController;
