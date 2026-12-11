using MediatR;
using Microsoft.AspNetCore.Mvc;
using Trailblazers.Backend.Core.Application.Features.Exams.GetExamMetadata;
using Trailblazers.Backend.Core.Application.Features.Exams.StartExam;
using Trailblazers.Backend.Core.Application.Features.Exams.SubmitExam;
using Trailblazers.Backend.Core.Application.Features.Exams.GetExamResult;
using Trailblazers.Backend.Core.Application.Exceptions;
using Trailblazers.Backend.Core.Domain.Enums;

namespace Trailblazers.Backend.WebApi.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ExamsController(IMediator mediator) : ControllerBase
    {
        [HttpGet("metadata")]
        public async Task<IActionResult> GetMetadata(CancellationToken cancellationToken)
        {
            try
            {
                var result = await mediator.Send(new GetExamMetadataQuery(), cancellationToken);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = "Failed to load exam metadata.", details = ex.Message });
            }
        }

        [HttpPost("start")]
        public async Task<IActionResult> StartExam([FromBody] StartExamRequestDto request,
            CancellationToken cancellationToken)
        {
            try
            {
                var examMode = Enum.TryParse<ExamMode>(request.ExamMode, ignoreCase: true, out var parsedMode)
                    ? parsedMode
                    : ExamMode.FullMock;

                var command = new StartExamCommand(
                    request.StudentEmail,
                    request.Year,
                    request.Subjects,
                    examMode,
                    request.DurationMinutes);
                var result = await mediator.Send(command, cancellationToken);
                return Ok(result);
            }
            catch (ValidationException ex)
            {
                return StatusCode(403, new { error = ex.Message });
            }
            catch (NotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = "Failed to initialize exam session.", details = ex.Message });
            }
        }

        [HttpPost("quick-test/start")]
        public async Task<IActionResult> StartQuickTest([FromBody] StartQuickTestRequestDto request,
            CancellationToken cancellationToken)
        {
            try
            {
                var command = new StartExamCommand(
                    StudentEmail: request.StudentEmail,
                    Year: 0,
                    Subjects: request.Subjects,
                    ExamMode: ExamMode.QuickTest,
                    DurationMinutes: request.DurationMinutes);
                var result = await mediator.Send(command, cancellationToken);
                return Ok(result);
            }
            catch (ValidationException ex)
            {
                return StatusCode(403, new { error = ex.Message });
            }
            catch (NotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = "Failed to initialize quick test session.", details = ex.InnerException?.Message ?? ex.Message });
            }
        }

        [HttpPost("submit")]
        public async Task<IActionResult> SubmitExam([FromBody] SubmitExamRequestDto request,
            CancellationToken cancellationToken)
        {
            try
            {
                var command = new SubmitExamCommand(request.SessionId, request.StudentAnswers);
                var result = await mediator.Send(command, cancellationToken);
                return Ok(result);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = "Failed to submit exam session.", details = ex.Message });
            }
        }

        [HttpGet("sessions/{sessionId}/result")]
        public async Task<IActionResult> GetExamResult(Guid sessionId, CancellationToken cancellationToken)
        {
            try
            {
                var result = await mediator.Send(new GetExamResultQuery(sessionId), cancellationToken);
                return Ok(result);
            }
            catch (NotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = "Failed to load exam performance report.", details = ex.Message });
            }
        }
    }

    public class StartExamRequestDto
    {
        public string StudentEmail { get; set; } = string.Empty;
        public int Year { get; set; }
        public List<string> Subjects { get; set; } = [];
        public string? ExamMode { get; set; }
        public int? DurationMinutes { get; set; }
    }

    public class StartQuickTestRequestDto
    {
        public string StudentEmail { get; set; } = string.Empty;
        public List<string> Subjects { get; set; } = [];
        public int DurationMinutes { get; set; } = 15;
    }

    public class SubmitExamRequestDto
    {
        public Guid SessionId { get; set; }
        public Dictionary<Guid, char> StudentAnswers { get; set; } = [];
    }
}
