using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Features.Diagnostics;

// This controller establishes the pattern every feature will follow:
// Features/<FeatureName>/ contains the controller, its DTOs and (later) its service.
// Keeping a feature's files together makes it easy to find everything for, say,
// "Knowledge Base" in one folder instead of hunting across Controllers/, Models/, Services/.
[ApiController]
[Route("api/system")]
[AllowAnonymous]   // public diagnostics; the fallback policy would otherwise require a token

public class SystemController(IWebHostEnvironment environment) : ControllerBase
{
    // GET /api/system/info
    // The React app calls this in Chunk 1.2 to prove frontend <-> backend communication.
    [HttpGet("info")]
    public ActionResult<SystemInfoResponse> GetInfo()
    {
        return Ok(new SystemInfoResponse(
            Name: "AI Customer Support Platform",
            Version: typeof(SystemController).Assembly.GetName().Version?.ToString() ?? "unknown",
            Environment: environment.EnvironmentName,
            ServerTimeUtc: DateTime.UtcNow));
    }

    // GET /api/system/throw (Development only)
    // Deliberately throws so you can watch GlobalExceptionHandler at work:
    // the log shows the full exception, while the client receives clean ProblemDetails JSON.
    [HttpGet("throw")]
    public IActionResult Throw()
    {
        if (!environment.IsDevelopment())
            return NotFound();

        throw new InvalidOperationException("Test exception from /api/system/throw (Development only).");
    }
}

// A DTO (Data Transfer Object) defines exactly what leaves the API.
// Returning DTOs, never EF entities, keeps internal fields (e.g. an assistant's
// system prompt) from leaking to clients by accident.
public record SystemInfoResponse(string Name, string Version, string Environment, DateTime ServerTimeUtc);
