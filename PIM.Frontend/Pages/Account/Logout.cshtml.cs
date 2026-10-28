using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace PIM.Frontend.Pages.Account;

public class LogoutModel : PageModel
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    public LogoutModel(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await RevokeBackendSessionAsync();
        HttpContext.Session.Clear();
        await HttpContext.SignOutAsync("PimCookieAuth");
        return RedirectToPage("/Account/Login");
    }

    public async Task<IActionResult> OnGetAsync()
    {
        await RevokeBackendSessionAsync();
        HttpContext.Session.Clear();
        await HttpContext.SignOutAsync("PimCookieAuth");
        return RedirectToPage("/Account/Login");
    }

    private async Task RevokeBackendSessionAsync()
    {
        var token = HttpContext.Session.GetString("TokenJWT");
        if (string.IsNullOrWhiteSpace(token)) return;

        try
        {
            var client = _httpClientFactory.CreateClient("BackendClient");
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/fs/logout");
            req.Headers.Add("X-API-Key", _configuration["BackendApi:ApiKey"] ?? "");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            await client.SendAsync(req);
        }
        catch
        {
            // Ignore backend errors on logout
        }
    }
}
