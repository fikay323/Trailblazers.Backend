using MediatR;
using Microsoft.AspNetCore.Identity;
using Trailblazers.Backend.Core.Application.Common.Helpers;
using Trailblazers.Backend.Core.Application.DTOs;
using Trailblazers.Backend.Core.Application.Exceptions;
using Trailblazers.Backend.Core.Application.Interfaces;
using Trailblazers.Backend.Core.Domain.Entities;

namespace Trailblazers.Backend.Core.Application.Features.Exams.GetExamResult
{
	public record GetExamResultQuery(Guid SessionId) : IRequest<ExamResultResponseDto>;

	public class GetExamResultQueryHandler(
		IExamSessionRepository sessionRepository,
		IExamQuestionRepository questionRepository,
		UserManager<ApplicationUser> userManager)
		: IRequestHandler<GetExamResultQuery, ExamResultResponseDto>
	{
		public async Task<ExamResultResponseDto> Handle(GetExamResultQuery request, CancellationToken cancellationToken)
		{
			if (request == null)
				throw new ArgumentNullException(nameof(request));

			var result = await sessionRepository.GetResultBySessionIdAsync(request.SessionId);
			if (result == null || result.Session == null)
			{
				throw new NotFoundException($"Exam result for session {request.SessionId} was not found.");
			}

			if (!result.Session.IsCompleted)
			{
				throw new NotFoundException($"Exam session {request.SessionId} is not completed.");
			}

			var session = result.Session;
			var answers = session.Answers ?? [];
			var answersMap = answers.ToDictionary(a => a.QuestionId, a => a.SelectedOption);

			var questionIds = (session.AssignedQuestionIds != null && session.AssignedQuestionIds.Count > 0)
				? session.AssignedQuestionIds
				: answers.Select(a => a.QuestionId).ToList();

			var questionsList = (await questionRepository.GetByIdsAsync(questionIds)).ToList();
			var questionsById = questionsList.ToDictionary(q => q.Id);

			// Preserve exact assigned question order so Q1..QN in review matches the test experience
			var orderedQuestions = new List<ExamQuestion>(questionIds.Count);
			foreach (var qId in questionIds)
			{
				if (questionsById.TryGetValue(qId, out var q))
				{
					orderedQuestions.Add(q);
				}
			}

			var reviewQuestions = new List<ReviewQuestionDto>(orderedQuestions.Count);
			foreach (var question in orderedQuestions)
			{
				answersMap.TryGetValue(question.Id, out var selectedChar);
				string? selectedStr = (selectedChar == '\0' || selectedChar == '-') ? null : selectedChar.ToString();

				reviewQuestions.Add(new ReviewQuestionDto(
					Id: question.Id,
					Subject: question.Subject.ToString(),
					QuestionText: question.QuestionText,
					Options: question.Options,
					SelectedOption: selectedStr,
					CorrectOption: question.CorrectOption.ToString(),
					ComprehensionPassage: question.ComprehensionPassage,
					ImageUrl: question.ImageUrl,
					ExamYear: question.ExamYear
				));
			}

			var subjectPerformance = reviewQuestions
				.GroupBy(rq => rq.Subject)
				.Select(g => new SubjectPerformanceDto(
					Subject: g.Key,
					Score: g.Count(rq => string.Equals(rq.SelectedOption, rq.CorrectOption, StringComparison.OrdinalIgnoreCase)),
					TotalQuestions: g.Count()
				))
				.ToList();

			var elapsedTimeSeconds = Math.Max(0, (result.CompletedAt - session.StartTime).TotalSeconds);

			var totalQuestionsCount = (session.AssignedQuestionIds != null && session.AssignedQuestionIds.Count > 0)
				? session.AssignedQuestionIds.Count
				: orderedQuestions.Count;

			var selectedSubjects = (session.SelectedSubjects != null && session.SelectedSubjects.Count > 0)
				? session.SelectedSubjects
				: subjectPerformance.Select(s => s.Subject).ToList();

			var studentUser = await userManager.FindByEmailAsync(session.StudentEmail);

			return new ExamResultResponseDto(
				SessionId: session.Id,
				StudentEmail: session.StudentEmail,
				TargetYear: session.TargetYear,
				OverallScore: result.TotalScore,
				TotalQuestions: totalQuestionsCount,
				CompletedAt: result.CompletedAt,
				ElapsedTimeSeconds: elapsedTimeSeconds,
				SubjectPerformance: subjectPerformance,
				ReviewQuestions: reviewQuestions,
				ExamMode: session.ExamMode.ToString(),
				DurationMinutes: session.DurationMinutes,
				SelectedSubjects: selectedSubjects,
				StudentName: studentUser?.FullName,
				StudentPhoneNumber: studentUser?.PhoneNumber,
				IsPhoneAccount: PhoneHelper.IsSyntheticEmail(session.StudentEmail)
			);
		}
	}
}
