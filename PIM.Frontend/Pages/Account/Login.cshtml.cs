using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace PIM.Frontend.Pages.Account;

[AllowAnonymous]
public class LoginModel : PageModel
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    [BindProperty]
    [Required(ErrorMessage = "Pole \"Użytkownik\" jest wymagane.")]
    public string Username { get; set; } = string.Empty;

    [BindProperty]
    [Required(ErrorMessage = "Pole \"Hasło\" jest wymagane.")]
    public string Password { get; set; } = string.Empty;

    public string? ErrorMessage { get; set; }

    public LoginModel(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
    }

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true && !string.IsNullOrEmpty(HttpContext.Session.GetString("TokenJWT")))
        {
            return RedirectToPage("/Index");
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
            return Page();

        var apiKey = _configuration["BackendApi:ApiKey"] ?? "";
        var client = _httpClientFactory.CreateClient("BackendClient");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/fs/login");
        request.Headers.Add("X-API-Key", apiKey);
        request.Headers.Add("X-PIM-Client-IP", HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        request.Content = new StringContent(
            JsonSerializer.Serialize(new { login = Username, password = Password }),
            Encoding.UTF8,
            "application/json");

        try
        {
            using var response = await client.SendAsync(request);
            var json = await response.Content.ReadAsStringAsync();

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool success = root.TryGetProperty("success", out var s) && s.GetBoolean();

            if (!response.IsSuccessStatusCode || !success)
            {
                ErrorMessage = root.TryGetProperty("message", out var msg)
                    ? msg.GetString()
                    : "Nieprawidłowy login lub hasło.";
                return Page();
            }

            string token = root.TryGetProperty("token", out var tok) ? tok.GetString() ?? "" : "";
            string username = root.TryGetProperty("username", out var u) ? u.GetString() ?? Username : Username;
            string role = root.TryGetProperty("role", out var r) ? r.GetString() ?? "user" : "user";
            string nopr = root.TryGetProperty("nopr", out var n) ? n.ToString() : "";

            if (string.IsNullOrWhiteSpace(token))
            {
                ErrorMessage = "Błąd uwierzytelnienia: serwer nie zwrócił tokenu sesji.";
                return Page();
            }

            HttpContext.Session.Clear();
            HttpContext.Session.SetString("TokenJWT", token);
            HttpContext.Session.SetString("UserName", username);
            HttpContext.Session.SetString("Role", role);
            HttpContext.Session.SetString("Nopr", nopr);

            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, username),
                new(ClaimTypes.Role, role),
                new("nopr", nopr)
            };
            var identity = new ClaimsIdentity(claims, "PimCookieAuth");
            await HttpContext.SignInAsync("PimCookieAuth", new ClaimsPrincipal(identity));

            return RedirectToPage("/Index");
        }
        catch
        {
            ErrorMessage = "Błąd komunikacji z serwerem uwierzytelniania.";
            return Page();
        }
    }
}
