using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Trailblazers.Backend.Core.Application.Common.Helpers;
using Trailblazers.Backend.Core.Application.Interfaces;
using Trailblazers.Backend.Core.Domain.Entities;
using Trailblazers.Backend.Core.Domain.Enums;
using Trailblazers.Backend.Infrastructure.Persistence;
using Trailblazers.Backend.WebApi.Authentication;

namespace Trailblazers.Backend.WebApi.Controllers
{
    [ApiController]
    [Route("api/admin/students")]
    [ServiceFilter(typeof(ApiKeyAuthFilter))]
    public class AdminStudentsController(
        UserManager<ApplicationUser> userManager,
        IExamSessionRepository sessionRepository,
        IImageStorageService imageStorageService,
        ApplicationDbContext dbContext,
        IMailService mailService,
        IEmailTemplateService emailTemplateService,
        IConfiguration configuration,
        ILogger<AdminStudentsController> logger) : ControllerBase
    {
        [HttpGet]
        public async Task<IActionResult> GetAllStudents(CancellationToken cancellationToken)
        {
            // 1. Gather all users and staff in the system
            var allUsers = await userManager.Users.ToListAsync(cancellationToken);
            var adminUsers = await userManager.GetUsersInRoleAsync("Admin");
            var instructorUsers = await userManager.GetUsersInRoleAsync("Instructor");
            var staffUserIds = adminUsers.Select(u => u.Id).Concat(instructorUsers.Select(u => u.Id)).ToHashSet();
            var staffEmails = new HashSet<string>(
                adminUsers.Concat(instructorUsers).Select(u => (u.Email ?? string.Empty).Trim().ToLowerInvariant()),
                StringComparer.OrdinalIgnoreCase);

            // 2. Identify students currently in "Student" role
            var students = (await userManager.GetUsersInRoleAsync("Student")).ToList();
            var studentUserIds = students.Select(s => s.Id).ToHashSet();
            var studentEmails = new HashSet<string>(
                students.Select(s => (s.Email ?? string.Empty).Trim().ToLowerInvariant()),
                StringComparer.OrdinalIgnoreCase);

            // Auto-heal any existing ApplicationUsers who are neither Admin nor Instructor: they are students!
            foreach (var user in allUsers)
            {
                if (!staffUserIds.Contains(user.Id) && !studentUserIds.Contains(user.Id))
                {
                    var cleanEmail = (user.Email ?? string.Empty).Trim().ToLowerInvariant();
                    await userManager.AddToRoleAsync(user, "Student");
                    students.Add(user);
                    studentUserIds.Add(user.Id);
                    if (!string.IsNullOrWhiteSpace(cleanEmail))
                    {
                        studentEmails.Add(cleanEmail);
                    }
                    logger.LogInformation("Assigned missing 'Student' role to existing user {Email} ({Name})", user.Email, user.FullName);
                }
            }

            // 3. Inspect StaffInvitations (case-insensitive for 'Student')
            var studentInvites = await dbContext.StaffInvitations
                .Where(x => x.Role.ToLower() == "student")
                .ToListAsync(cancellationToken);

            var invitesByEmail = studentInvites
                .Where(x => !string.IsNullOrWhiteSpace(x.Email))
                .GroupBy(x => x.Email.Trim().ToLowerInvariant())
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedAt).First());

            // 4. Inspect Submissions (find all registrations and anyone enrolled)
            var registrationSubmissions = await dbContext.Submissions
                .Where(s => s.Type == SubmissionType.Registration)
                .ToListAsync(cancellationToken);

            var submissionsByEmail = registrationSubmissions
                .Where(s => !string.IsNullOrWhiteSpace(s.Email))
                .GroupBy(s => s.Email.Trim().ToLowerInvariant())
                .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.CreatedAt).First());

            // Sync from student invitations
            foreach (var invite in studentInvites)
            {
                var cleanEmail = (invite.Email ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(cleanEmail) || studentEmails.Contains(cleanEmail))
                {
                    continue;
                }

                var existingUser = await userManager.FindByEmailAsync(cleanEmail);
                if (existingUser != null)
                {
                    if (!staffUserIds.Contains(existingUser.Id))
                    {
                        var roles = await userManager.GetRolesAsync(existingUser);
                        if (!roles.Contains("Student"))
                        {
                            await userManager.AddToRoleAsync(existingUser, "Student");
                        }
                        students.Add(existingUser);
                        studentEmails.Add(cleanEmail);
                    }
                }
                else
                {
                    submissionsByEmail.TryGetValue(cleanEmail, out var sub);
                    string? phone = null;
                    if (!string.IsNullOrWhiteSpace(sub?.Metadata))
                    {
                        try
                        {
                            using var doc = System.Text.Json.JsonDocument.Parse(sub.Metadata);
                            if (doc.RootElement.TryGetProperty("PhoneNumber", out var pProp))
                            {
                                phone = pProp.GetString();
                            }
                            else if (doc.RootElement.TryGetProperty("Phone", out var pProp2))
                            {
                                phone = pProp2.GetString();
                            }
                        }
                        catch { }
                    }

                    var normalizedPhone = !string.IsNullOrWhiteSpace(phone) ? PhoneHelper.Normalize(phone) : null;
                    if (string.IsNullOrWhiteSpace(normalizedPhone) ||
                        await dbContext.Users.AnyAsync(u => u.PhoneNumber == normalizedPhone, cancellationToken))
                    {
                        normalizedPhone = null;
                    }

                    var newUser = new ApplicationUser
                    {
                        UserName = cleanEmail,
                        Email = cleanEmail,
                        FullName = invite.FullName,
                        PhoneNumber = normalizedPhone,
                        EmailConfirmed = invite.IsAccepted,
                        IsActive = true,
                        CreatedAt = invite.CreatedAt
                    };

                    var tempPassword = Guid.NewGuid().ToString("N") + "!Aa1";
                    try
                    {
                        var createRes = await userManager.CreateAsync(newUser, tempPassword);
                        if (createRes.Succeeded)
                        {
                            await userManager.AddToRoleAsync(newUser, "Student");
                            students.Add(newUser);
                            studentEmails.Add(cleanEmail);
                            logger.LogInformation("Provisioned student ApplicationUser from invitation for {Email} ({Name})",
                                cleanEmail, invite.FullName);
                        }
                    }
                    catch (DbUpdateException ex)
                    {
                        logger.LogWarning(ex, "Skipped provisioning duplicate ApplicationUser from invitation for {Email}", cleanEmail);
                    }
                }
            }

            // Sync from registrations where AccountCreated is true
            foreach (var (subEmail, sub) in submissionsByEmail)
            {
                if (studentEmails.Contains(subEmail) || staffEmails.Contains(subEmail)) continue;

                bool accountCreated = false;
                string? phone = null;
                if (!string.IsNullOrWhiteSpace(sub.Metadata))
                {
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(sub.Metadata);
                        if (doc.RootElement.TryGetProperty("AccountCreated", out var acProp))
                        {
                            accountCreated = acProp.ValueKind == System.Text.Json.JsonValueKind.True ||
                                             (acProp.ValueKind == System.Text.Json.JsonValueKind.String &&
                                              string.Equals(acProp.GetString(), "true", StringComparison.OrdinalIgnoreCase));
                        }
                        if (doc.RootElement.TryGetProperty("PhoneNumber", out var pProp))
                        {
                            phone = pProp.GetString();
                        }
                        else if (doc.RootElement.TryGetProperty("Phone", out var pProp2))
                        {
                            phone = pProp2.GetString();
                        }
                    }
                    catch { }
                }

                if (accountCreated)
                {
                    var existingUser = await userManager.FindByEmailAsync(subEmail);
                    if (existingUser != null)
                    {
                        if (!staffUserIds.Contains(existingUser.Id))
                        {
                            var roles = await userManager.GetRolesAsync(existingUser);
                            if (!roles.Contains("Student"))
                            {
                                await userManager.AddToRoleAsync(existingUser, "Student");
                            }
                            students.Add(existingUser);
                            studentEmails.Add(subEmail);
                        }
                    }
                    else
                    {
                        var normalizedPhone = !string.IsNullOrWhiteSpace(phone) ? PhoneHelper.Normalize(phone) : null;
                        if (string.IsNullOrWhiteSpace(normalizedPhone) ||
                            await dbContext.Users.AnyAsync(u => u.PhoneNumber == normalizedPhone, cancellationToken))
                        {
                            normalizedPhone = null;
                        }

                        var newUser = new ApplicationUser
                        {
                            UserName = subEmail,
                            Email = subEmail,
                            FullName = sub.Name,
                            PhoneNumber = normalizedPhone,
                            EmailConfirmed = false,
                            IsActive = true,
                            CreatedAt = sub.CreatedAt
                        };

                        var tempPassword = Guid.NewGuid().ToString("N") + "!Aa1";
                        try
                        {
                            var createRes = await userManager.CreateAsync(newUser, tempPassword);
                            if (createRes.Succeeded)
                            {
                                await userManager.AddToRoleAsync(newUser, "Student");
                                students.Add(newUser);
                                studentEmails.Add(subEmail);
                                logger.LogInformation("Provisioned student ApplicationUser from registration for {Email} ({Name})",
                                    subEmail, sub.Name);
                            }
                        }
                        catch (DbUpdateException ex)
                        {
                            logger.LogWarning(ex, "Skipped provisioning duplicate ApplicationUser from registration for {Email}", subEmail);
                        }
                    }
                }
            }

            var allResults = (await sessionRepository.GetAllResultsAsync(cancellationToken)).ToList();

            var studentDtos = students.Select(s =>
            {
                var sEmail = (s.Email ?? string.Empty).Trim().ToLowerInvariant();
                var studentResults = allResults.Where(r => r.CandidateId == sEmail).ToList();
                var fullMockResults = studentResults.Where(r => (r.Session?.ExamMode ?? ExamMode.FullMock) == ExamMode.FullMock).ToList();
                var quickTestResults = studentResults.Where(r => r.Session?.ExamMode == ExamMode.QuickTest).ToList();
                var testsCount = studentResults.Count;

                static double CalcAvg(List<ExamResult> list)
                {
                    if (list.Count == 0) return 0;
                    return Math.Round(list.Average(r =>
                    {
                        var totalQ = (r.Session?.AssignedQuestionIds != null && r.Session.AssignedQuestionIds.Count > 0)
                            ? r.Session.AssignedQuestionIds.Count
                            : 50;
                        return totalQ > 0 ? (double)r.TotalScore / totalQ * 100 : 0;
                    }), 1);
                }

                double avgScore = CalcAvg(studentResults);
                double fullMockAvg = CalcAvg(fullMockResults);
                double quickTestAvg = CalcAvg(quickTestResults);

                invitesByEmail.TryGetValue(sEmail, out var invite);
                submissionsByEmail.TryGetValue(sEmail, out var sub);

                string? inviteUrl = null;
                if (!string.IsNullOrWhiteSpace(sub?.Metadata))
                {
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(sub.Metadata);
                        if (doc.RootElement.TryGetProperty("AccountInviteUrl", out var urlProp))
                        {
                            inviteUrl = urlProp.GetString();
                        }
                    }
                    catch { }
                }

                // An account is ONLY "Pending Activation" if there is an active, unaccepted, unexpired student invitation,
                // and the student has not completed any exams yet.
                // All other students (including all previous students and active test takers) are Active.
                bool isPendingActivation = invite != null && !invite.IsAccepted && invite.ExpiresAt > DateTimeOffset.UtcNow && testsCount == 0;
                bool isActivated = !isPendingActivation;

                // Auto-heal existing active students whose EmailConfirmed flag was left false in Identity
                if (isActivated && !s.EmailConfirmed)
                {
                    s.EmailConfirmed = true;
                    _ = userManager.UpdateAsync(s);
                }

                string status;
                if (!s.IsActive)
                {
                    status = "Suspended";
                }
                else if (isPendingActivation)
                {
                    status = "Pending Activation";
                }
                else
                {
                    status = "Active";
                }

                return new AdminStudentListItemDto
                {
                    Id = s.Id,
                    FullName = s.FullName,
                    Email = s.Email ?? string.Empty,
                    PhoneNumber = s.PhoneNumber,
                    IsPhoneAccount = PhoneHelper.IsSyntheticEmail(s.Email),
                    IsActive = s.IsActive,
                    Status = status,
                    IsActivated = isActivated,
                    IsPendingActivation = isPendingActivation,
                    InviteUrl = inviteUrl,
                    DisabledReason = s.DisabledReason,
                    ProfilePictureUrl = s.ProfilePictureUrl,
                    TotalTestsTaken = testsCount,
                    AverageScore = avgScore,
                    FullMockTestsTaken = fullMockResults.Count,
                    FullMockAverageScore = fullMockAvg,
                    QuickTestsTaken = quickTestResults.Count,
                    QuickTestAverageScore = quickTestAvg,
                    CreatedAt = s.CreatedAt
                };
            }).OrderByDescending(s => s.CreatedAt).ToList();

            return Ok(studentDtos);
        }

        [HttpPost("{id:guid}/status")]
        public async Task<IActionResult> ToggleStudentStatus(
            Guid id,
            [FromBody] UpdateStudentStatusRequestDto request)
        {
            if (User.Identity?.IsAuthenticated == true && !User.IsInRole("Admin"))
            {
                return StatusCode(403, new { error = "Access denied: Only Administrators can modify student account fee status." });
            }

            var user = await userManager.FindByIdAsync(id.ToString());
            if (user == null)
            {
                return NotFound(new { error = "Student not found." });
            }

            user.IsActive = request.IsActive;
            user.DisabledReason = request.IsActive ? null : (request.Reason?.Trim() ?? "Account deactivated by administration.");

            var updateResult = await userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                var errors = string.Join("; ", updateResult.Errors.Select(e => e.Description));
                return BadRequest(new { error = errors });
            }

            logger.LogInformation("Admin updated student {Email} status: IsActive={IsActive}, Reason={Reason}",
                user.Email, user.IsActive, user.DisabledReason);

            return Ok(new
            {
                message = user.IsActive ? "Student account activated successfully." : "Student account deactivated.",
                user.Id,
                user.Email,
                user.IsActive,
                user.DisabledReason
            });
        }

        [HttpGet("{email}/history")]
        public async Task<IActionResult> GetStudentHistory(string email, CancellationToken cancellationToken)
        {
            var normalizedEmail = email.Trim().ToLowerInvariant();
            var results = (await sessionRepository.GetResultsByStudentEmailAsync(normalizedEmail, cancellationToken)).ToList();

            var attempts = results.Select(r =>
            {
                var totalQuestions = (r.Session?.AssignedQuestionIds != null && r.Session.AssignedQuestionIds.Count > 0)
                    ? r.Session.AssignedQuestionIds.Count
                    : (r.Session?.Answers?.Count ?? 0);

                var percentage = totalQuestions > 0
                    ? Math.Round((double)r.TotalScore / totalQuestions * 100, 1)
                    : 0;

                return new
                {
                    SessionId = r.SessionId,
                    TargetYear = r.Session?.TargetYear ?? 0,
                    ExamMode = (r.Session?.ExamMode ?? ExamMode.FullMock).ToString(),
                    DurationMinutes = r.Session?.DurationMinutes ?? 120,
                    SelectedSubjects = r.Session?.SelectedSubjects ?? [],
                    TotalScore = r.TotalScore,
                    TotalQuestions = totalQuestions,
                    Percentage = percentage,
                    CompletedAt = r.CompletedAt,
                    StartTime = r.Session?.StartTime ?? r.CompletedAt
                };
            }).ToList();

            var fullMockAttempts = attempts.Where(a => !string.Equals(a.ExamMode, nameof(ExamMode.QuickTest), StringComparison.OrdinalIgnoreCase)).ToList();
            var quickTestAttempts = attempts.Where(a => string.Equals(a.ExamMode, nameof(ExamMode.QuickTest), StringComparison.OrdinalIgnoreCase)).ToList();

            return Ok(new
            {
                StudentEmail = normalizedEmail,
                TotalTestsTaken = attempts.Count,
                AveragePercentage = attempts.Count > 0 ? Math.Round(attempts.Average(a => a.Percentage), 1) : 0,
                HighestPercentage = attempts.Count > 0 ? attempts.Max(a => a.Percentage) : 0,
                FullMockTestsTaken = fullMockAttempts.Count,
                FullMockAveragePercentage = fullMockAttempts.Count > 0 ? Math.Round(fullMockAttempts.Average(a => a.Percentage), 1) : 0,
                FullMockHighestPercentage = fullMockAttempts.Count > 0 ? fullMockAttempts.Max(a => a.Percentage) : 0,
                QuickTestsTaken = quickTestAttempts.Count,
                QuickTestAveragePercentage = quickTestAttempts.Count > 0 ? Math.Round(quickTestAttempts.Average(a => a.Percentage), 1) : 0,
                QuickTestHighestPercentage = quickTestAttempts.Count > 0 ? quickTestAttempts.Max(a => a.Percentage) : 0,
                Attempts = attempts
            });
        }

        [HttpGet("exam-results")]
        public async Task<IActionResult> GetAllExamResults(
            [FromQuery] string? mode = "All",
            [FromQuery] string? search = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 5, 100);

            var allResults = (await sessionRepository.GetAllResultsAsync(cancellationToken)).ToList();

            var usersByEmail = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Email != null)
                .ToDictionaryAsync(
                    u => u.Email!.Trim().ToLowerInvariant(),
                    u => new { u.FullName, u.PhoneNumber },
                    cancellationToken);

            var mapped = allResults.Select(r =>
            {
                var emailKey = (r.CandidateId ?? string.Empty).Trim().ToLowerInvariant();
                usersByEmail.TryGetValue(emailKey, out var userInfo);

                var totalQuestions = (r.Session?.AssignedQuestionIds != null && r.Session.AssignedQuestionIds.Count > 0)
                    ? r.Session.AssignedQuestionIds.Count
                    : (r.Session?.Answers?.Count ?? 0);

                var percentage = totalQuestions > 0
                    ? Math.Round((double)r.TotalScore / totalQuestions * 100, 1)
                    : 0;

                var examMode = r.Session?.ExamMode ?? ExamMode.FullMock;

                return new AdminExamResultListItemDto
                {
                    SessionId = r.SessionId,
                    StudentName = userInfo?.FullName ?? emailKey,
                    StudentEmail = emailKey,
                    StudentPhoneNumber = userInfo?.PhoneNumber,
                    IsPhoneAccount = PhoneHelper.IsSyntheticEmail(emailKey),
                    ExamMode = examMode.ToString(),
                    DurationMinutes = r.Session?.DurationMinutes ?? 120,
                    TargetYear = r.Session?.TargetYear ?? 0,
                    SelectedSubjects = r.Session?.SelectedSubjects ?? [],
                    TotalScore = r.TotalScore,
                    TotalQuestions = totalQuestions,
                    Percentage = percentage,
                    CompletedAt = r.CompletedAt
                };
            }).ToList();

            var fullMockCount = mapped.Count(x => !string.Equals(x.ExamMode, nameof(ExamMode.QuickTest), StringComparison.OrdinalIgnoreCase));
            var quickTestCount = mapped.Count(x => string.Equals(x.ExamMode, nameof(ExamMode.QuickTest), StringComparison.OrdinalIgnoreCase));
            var fullMockAvg = fullMockCount > 0
                ? Math.Round(mapped.Where(x => !string.Equals(x.ExamMode, nameof(ExamMode.QuickTest), StringComparison.OrdinalIgnoreCase)).Average(x => x.Percentage), 1)
                : 0;
            var quickTestAvg = quickTestCount > 0
                ? Math.Round(mapped.Where(x => string.Equals(x.ExamMode, nameof(ExamMode.QuickTest), StringComparison.OrdinalIgnoreCase)).Average(x => x.Percentage), 1)
                : 0;

            IEnumerable<AdminExamResultListItemDto> filtered = mapped;

            if (!string.IsNullOrWhiteSpace(mode) && !string.Equals(mode, "All", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(x => string.Equals(x.ExamMode, mode.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var q = search.Trim().ToLowerInvariant();
                filtered = filtered.Where(x =>
                    x.StudentName.ToLowerInvariant().Contains(q) ||
                    x.StudentEmail.ToLowerInvariant().Contains(q) ||
                    (x.StudentPhoneNumber != null && x.StudentPhoneNumber.ToLowerInvariant().Contains(q)) ||
                    x.SelectedSubjects.Any(s => s.ToLowerInvariant().Contains(q)));
            }

            var filteredList = filtered.ToList();
            var totalCount = filteredList.Count;
            var pagedItems = filteredList
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return Ok(new AdminExamResultsResponseDto
            {
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
                FullMockCount = fullMockCount,
                QuickTestCount = quickTestCount,
                FullMockAveragePercentage = fullMockAvg,
                QuickTestAveragePercentage = quickTestAvg,
                Items = pagedItems
            });
        }

        [HttpDelete("{id:guid}/profile-picture")]
        public async Task<IActionResult> DeleteStudentProfilePicture(
            Guid id,
            [FromBody] DeleteProfilePictureByAdminRequestDto? request = null,
            [FromQuery] string? reason = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var student = await userManager.FindByIdAsync(id.ToString());
                if (student == null)
                {
                    return NotFound(new { error = "Student not found." });
                }

                var effectiveReason = !string.IsNullOrWhiteSpace(request?.Reason)
                    ? request.Reason.Trim()
                    : (!string.IsNullOrWhiteSpace(reason)
                        ? reason.Trim()
                        : "Profile picture did not comply with academy standards.");

                // Clean up Cloudinary asset if present (safe try/catch so storage errors don't block removal)
                if (!string.IsNullOrWhiteSpace(student.ProfilePicturePublicId))
                {
                    try
                    {
                        logger.LogInformation("Admin deleting Cloudinary asset {PublicId} for student {StudentId}",
                            student.ProfilePicturePublicId, student.Id);
                        await imageStorageService.DeleteImageAsync(student.ProfilePicturePublicId, cancellationToken);
                    }
                    catch (Exception cldEx)
                    {
                        logger.LogWarning(cldEx, "Cloudinary image deletion warning for {PublicId}", student.ProfilePicturePublicId);
                    }
                }

                student.ProfilePictureUrl = null;
                student.ProfilePicturePublicId = null;

                var updateResult = await userManager.UpdateAsync(student);
                if (!updateResult.Succeeded)
                {
                    var errors = string.Join("; ", updateResult.Errors.Select(e => e.Description));
                    return StatusCode(StatusCodes.Status500InternalServerError, new { error = errors });
                }

                var actorName = User.FindFirstValue("fullName")
                                ?? User.FindFirstValue(ClaimTypes.Name)
                                ?? "Academy Administration";

                // 1. Create in-app student notification for this specific student
                try
                {
                    try
                    {
                        await dbContext.Database.ExecuteSqlRawAsync(@"
                            CREATE TABLE IF NOT EXISTS student_notifications (
                                ""Id"" uuid NOT NULL PRIMARY KEY,
                                ""StudentId"" uuid NOT NULL,
                                ""StudentEmail"" character varying(256) NOT NULL,
                                ""Title"" character varying(200) NOT NULL,
                                ""Message"" character varying(2000) NOT NULL,
                                ""Type"" character varying(50) NOT NULL DEFAULT 'General',
                                ""IsRead"" boolean NOT NULL DEFAULT false,
                                ""CreatedAt"" timestamp with time zone NOT NULL,
                                ""CreatedBy"" character varying(200) NULL
                            );
                        ", cancellationToken);
                    }
                    catch { }

                    var notification = new StudentNotification
                    {
                        Id = Guid.NewGuid(),
                        StudentId = student.Id,
                        StudentEmail = student.Email ?? string.Empty,
                        Title = "Profile Picture Removed",
                        Message = $"Your profile picture was removed by {actorName}. Reason: {effectiveReason}",
                        Type = "ProfilePictureRemoved",
                        IsRead = false,
                        CreatedAt = DateTimeOffset.UtcNow,
                        CreatedBy = actorName
                    };
                    dbContext.StudentNotifications.Add(notification);

                    // 2. Create high-priority Announcement for Noticeboard
                    var noticeboardAnnouncement = new Announcement
                    {
                        Id = Guid.NewGuid(),
                        Title = "Profile Picture Notice - Removal Action",
                        Content = $"Official Notice for {student.FullName}: Your uploaded profile photograph was removed by {actorName}. Reason: {effectiveReason}. Please upload an appropriate passport photograph compliant with academy guidelines.",
                        Priority = AnnouncementPriority.Urgent,
                        TargetAudience = "All",
                        IsActive = true,
                        CreatedAt = DateTimeOffset.UtcNow,
                        AuthorName = actorName
                    };
                    dbContext.Announcements.Add(noticeboardAnnouncement);

                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (Exception dbEx)
                {
                    logger.LogWarning(dbEx, "Failed to persist student notification or announcement to database");
                }

                // Dispatch notification email to student
                try
                {
                    var portalUrl = configuration["Frontend:StudentPortalUrl"]
                                    ?? "https://learn.trailblazer.com/student/dashboard";

                    var emailHtml = emailTemplateService.RenderProfilePictureRemovedEmail(
                        student.FullName,
                        effectiveReason,
                        portalUrl);

                    await mailService.SendEmailAsync(
                        student.Email!,
                        "Profile Picture Removal Notice - Trailblazers Academy",
                        emailHtml,
                        isHtml: true);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to send profile picture removal email to {Email}", student.Email);
                }

                logger.LogInformation("Admin/Staff successfully removed profile picture for student {Email} with reason: {Reason}",
                    student.Email, effectiveReason);

                return Ok(new
                {
                    message = "Student profile picture removed successfully and notification dispatched.",
                    studentId = student.Id,
                    reason = effectiveReason
                });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception in DeleteStudentProfilePicture for student {StudentId}", id);
                return StatusCode(StatusCodes.Status500InternalServerError, new { error = ex.Message, details = ex.ToString() });
            }
        }
    }

    public class AdminStudentListItemDto
    {
        public Guid Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public bool IsPhoneAccount { get; set; }
        public bool IsActive { get; set; }
        public string Status { get; set; } = "Active"; // "Active", "Pending Activation", "Suspended"
        public bool IsActivated { get; set; }
        public bool IsPendingActivation { get; set; }
        public string? InviteUrl { get; set; }
        public string? DisabledReason { get; set; }
        public string? ProfilePictureUrl { get; set; }
        public int TotalTestsTaken { get; set; }
        public double AverageScore { get; set; }
        public int FullMockTestsTaken { get; set; }
        public double FullMockAverageScore { get; set; }
        public int QuickTestsTaken { get; set; }
        public double QuickTestAverageScore { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }

    public class AdminExamResultListItemDto
    {
        public Guid SessionId { get; set; }
        public string StudentName { get; set; } = string.Empty;
        public string StudentEmail { get; set; } = string.Empty;
        public string? StudentPhoneNumber { get; set; }
        public bool IsPhoneAccount { get; set; }
        public string ExamMode { get; set; } = "FullMock";
        public int DurationMinutes { get; set; } = 120;
        public int TargetYear { get; set; }
        public List<string> SelectedSubjects { get; set; } = [];
        public int TotalScore { get; set; }
        public int TotalQuestions { get; set; }
        public double Percentage { get; set; }
        public DateTimeOffset CompletedAt { get; set; }
    }

    public class AdminExamResultsResponseDto
    {
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int FullMockCount { get; set; }
        public int QuickTestCount { get; set; }
        public double FullMockAveragePercentage { get; set; }
        public double QuickTestAveragePercentage { get; set; }
        public List<AdminExamResultListItemDto> Items { get; set; } = [];
    }

    public class UpdateStudentStatusRequestDto
    {
        public bool IsActive { get; set; }
        public string? Reason { get; set; }
    }

    public class DeleteProfilePictureByAdminRequestDto
    {
        public string? Reason { get; set; }
    }
}
