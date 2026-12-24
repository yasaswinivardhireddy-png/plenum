using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Plenum.Api.Security;
using Plenum.Data;

namespace Plenum.Api.Controllers;

public sealed class NewUserForm
{
    [Required(ErrorMessage = "Enter an e-mail address."), EmailAddress(ErrorMessage = "This is not an e-mail address."), StringLength(200)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Enter a name."), StringLength(100)]
    public string Name { get; set; } = "";

    [Required, AllowedValues(Roles.Viewer, Roles.Operator, Roles.Admin, Roles.Agent, ErrorMessage = "Choose a role.")]
    public string Role { get; set; } = Roles.Viewer;

    [Required(ErrorMessage = "Enter a password."), StringLength(200, MinimumLength = 12, ErrorMessage = "Use at least 12 characters."), DataType(DataType.Password)]
    public string Password { get; set; } = "";
}

public sealed record UsersPage(IReadOnlyList<User> Users, NewUserForm Form);
public sealed record AuditPage(IReadOnlyList<AuditEntry> Entries, long? Next);

/// <summary>Server-rendered pages for the administrators of a customer. They need no script at all.</summary>
[Route("admin"), Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme, Roles = Roles.Admin), AutoValidateAntiforgeryToken]
public sealed class AdminController(PlenumDb db, AccountCheck accounts) : Controller
{
    private const int PageSize = 50;

    [HttpGet("")]
    public IActionResult Index() => RedirectToAction(nameof(Users));

    [HttpGet("users")]
    public async Task<IActionResult> Users(CancellationToken stop) => View(await PageAsync(new NewUserForm(), stop));

    [HttpPost("users")]
    public async Task<IActionResult> AddUser([Bind(Prefix = nameof(UsersPage.Form))] NewUserForm form, CancellationToken stop)
    {
        if (ModelState.IsValid)
        {
            db.Logins.Add(new Login { Email = form.Email });
            db.Users.Add(new User { Email = form.Email, Name = form.Name, Role = form.Role, PasswordHash = Accounts.Hash(form.Password) });
            db.Audit(User.EmailAddress(), "user-added", form.Email, form.Role);
            try
            {
                await db.SaveChangesAsync(stop);
                TempData["Done"] = $"Added {form.Email}.";
                return RedirectToAction(nameof(Users));
            }
            catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
            {
                db.ChangeTracker.Clear();
                ModelState.AddModelError("Form.Email", "This address cannot be used. It may already have an account.");
            }
        }
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return View(nameof(Users), await PageAsync(form, stop));
    }

    [HttpPost("users/{userId:int}/role")]
    public Task<IActionResult> ChangeRole(int userId, [AllowedValues(Roles.Viewer, Roles.Operator, Roles.Admin, Roles.Agent)] string role, CancellationToken stop) =>
        ChangeAsync(userId, user => user.Role = role, $"is now {role}", stop);

    [HttpPost("users/{userId:int}/disabled")]
    public Task<IActionResult> ChangeAccess(int userId, bool disabled, CancellationToken stop) =>
        ChangeAsync(userId, user => user.Disabled = disabled, disabled ? "can no longer sign in" : "can sign in again", stop);

    [HttpGet("audit")]
    public async Task<IActionResult> Audit(long? before, CancellationToken stop)
    {
        var entries = await db.AuditLog.AsNoTracking().Where(entry => before == null || entry.AuditId < before)
            .OrderByDescending(entry => entry.AuditId).Take(PageSize + 1).ToListAsync(stop);
        return View(new AuditPage([.. entries.Take(PageSize)], entries.Count > PageSize ? entries[PageSize - 1].AuditId : null));
    }

    private async Task<IActionResult> ChangeAsync(int userId, Action<User> change, string result, CancellationToken stop)
    {
        if (!ModelState.IsValid) return BadRequest();
        if (await db.Users.SingleOrDefaultAsync(user => user.UserId == userId, stop) is not { } user) return NotFound();
        if (user.Email == User.EmailAddress())
        {
            TempData["Problem"] = "You cannot change your own access. Ask another administrator.";
            return RedirectToAction(nameof(Users));
        }
        change(user);
        db.Audit(User.EmailAddress(), "user-changed", user.Email, result);
        await db.SaveChangesAsync(stop);
        accounts.Forget(user.Email);
        TempData["Done"] = $"{user.Name} {result}.";
        return RedirectToAction(nameof(Users));
    }

    private async Task<UsersPage> PageAsync(NewUserForm form, CancellationToken stop) =>
        new(await db.Users.AsNoTracking().OrderBy(user => user.Name).ToListAsync(stop), form);
}
