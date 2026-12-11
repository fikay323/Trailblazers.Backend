using MediatR;
using Trailblazers.Backend.Core.Application.DTOs;
using Trailblazers.Backend.Core.Application.Interfaces;
using Trailblazers.Backend.Core.Application.Exceptions;
using Trailblazers.Backend.Core.Domain.Entities;
using Trailblazers.Backend.Core.Domain.Enums;

namespace Trailblazers.Backend.Core.Application.Features.Exams.StartExam
{
	public record StartExamCommand(
		string StudentEmail,
		int Year,
		List<string> Subjects,
		ExamMode ExamMode = ExamMode.FullMock,
		int? DurationMinutes = null
	) : IRequest<ExamStartResponseDto>;

	public class StartExamCommandHandler(
		IExamQuestionRepository questionRepository,
		IExamSessionRepository sessionRepository,
		IStudentStatusService studentStatusService)
		: IRequestHandler<StartExamCommand, ExamStartResponseDto>
	{
		private const int FullMockDurationMinutes = 120;
		private const int QuickTest15MinQuestionCount = 20;
		private const int QuickTest30MinQuestionCount = 40;
		private const int QuickTestMaxSubjects = 4;

		public async Task<ExamStartResponseDto> Handle(StartExamCommand request, CancellationToken cancellationToken)
		{
			if (request == null)
				throw new ArgumentNullException(nameof(request));

			// Verify student account status (block deactivated/suspended accounts)
			var (isAllowed, reason) = await studentStatusService.ValidateStudentAccessAsync(request.StudentEmail, cancellationToken);
			if (!isAllowed)
			{
				throw new ValidationException($"Exam access restricted. {reason}");
			}

			var cleanSubjects = (request.Subjects ?? [])
				.Where(s => !string.IsNullOrWhiteSpace(s))
				.Select(s => s.Trim())
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();

			if (cleanSubjects.Count == 0)
			{
				throw new ArgumentException("At least one subject must be selected.");
			}

			List<ExamQuestion> questionsList;
			int durationMinutes;
			int targetYear;

			if (request.ExamMode == ExamMode.QuickTest)
			{
				if (cleanSubjects.Count > QuickTestMaxSubjects)
				{
					throw new ArgumentException($"Quick Test allows a maximum of {QuickTestMaxSubjects} subjects.");
				}

				durationMinutes = request.DurationMinutes ?? 15;
				if (durationMinutes != 15 && durationMinutes != 30)
				{
					throw new ArgumentException("Quick Test duration must be either 15 or 30 minutes.");
				}

				int targetQuestionCount = durationMinutes == 30
					? QuickTest30MinQuestionCount
					: QuickTest15MinQuestionCount;

				targetYear = 0; // Mixed random years across the question bank
				questionsList = (await questionRepository.GetRandomQuickTestQuestionsAsync(
					cleanSubjects,
					targetQuestionCount,
					cancellationToken)).ToList();

				if (questionsList.Count == 0)
				{
					throw new NotFoundException(
						$"No questions found for the selected Quick Test subjects: {string.Join(", ", cleanSubjects)}");
				}
			}
			else
			{
				durationMinutes = FullMockDurationMinutes;
				targetYear = request.Year;
				questionsList = (await questionRepository.GetQuestionsByYearAndSubjectsAsync(request.Year, cleanSubjects)).ToList();

				if (questionsList.Count == 0)
				{
					throw new NotFoundException(
						$"No exam questions found for year {request.Year} and subjects: {string.Join(", ", cleanSubjects)}");
				}
			}

			var sessionId = Guid.NewGuid();
			var startTime = DateTimeOffset.UtcNow;
			var endTime = startTime.AddMinutes(durationMinutes);

			var assignedQuestionIds = questionsList.Select(q => q.Id).ToList();
			var actualSubjects = questionsList
				.Select(q => q.Subject.ToString())
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();

			var session = new ExamSession(
				id: sessionId,
				studentEmail: request.StudentEmail,
				targetYear: targetYear,
				startTime: startTime,
				endTime: endTime,
				assignedQuestionIds: assignedQuestionIds,
				examMode: request.ExamMode,
				durationMinutes: durationMinutes,
				selectedSubjects: actualSubjects
			);

			await sessionRepository.AddAsync(session);

			// Map questions to QuestionDto (stripping CorrectOption)
			var questionDtos = questionsList.Select(q => new QuestionDto(
				q.Id,
				q.Subject.ToString(),
				q.QuestionText,
				q.Options,
				q.ImageUrl,
				q.ComprehensionPassage
			)).ToList();

			return new ExamStartResponseDto(
				SessionId: session.Id,
				EndTime: session.EndTime,
				Questions: questionDtos,
				ExamMode: session.ExamMode.ToString(),
				DurationMinutes: session.DurationMinutes
			);
		}
	}
}
