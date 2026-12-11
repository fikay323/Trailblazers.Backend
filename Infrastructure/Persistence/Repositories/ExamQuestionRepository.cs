using Microsoft.EntityFrameworkCore;
using Trailblazers.Backend.Core.Application.Interfaces;
using Trailblazers.Backend.Core.Domain.Entities;
using Trailblazers.Backend.Core.Domain.Enums;
using Trailblazers.Backend.Infrastructure.Extensions;

namespace Trailblazers.Backend.Infrastructure.Persistence.Repositories
{
    public class ExamQuestionRepository(ApplicationDbContext context) : IExamQuestionRepository
    {
        public async Task<IEnumerable<ExamQuestion>> GetQuestionsByYearAndSubjectsAsync(int year,
            IEnumerable<string> subjects)
        {
            var subjectsEnumList = new List<ExamSubject>();
            foreach (var s in subjects)
            {
                var parsedSubject = ExamSubjectExtensions.ToExamSubject(s);
                if (parsedSubject.HasValue)
                {
                    subjectsEnumList.Add(parsedSubject.Value);
                }
            }

            var finalQuestions = new List<ExamQuestion>();
            foreach (var subject in subjectsEnumList)
            {
                var threshold = subject == ExamSubject.English ? 50 : 40;

                // Sample primary questions directly in PostgreSQL using RANDOM()
                var primaryQuestions = await context.ExamQuestions
                    .AsNoTracking()
                    .Where(q => q.Subject == subject && q.ExamYear == year)
                    .OrderBy(_ => EF.Functions.Random())
                    .Take(threshold)
                    .ToListAsync();

                if (primaryQuestions.Count < threshold)
                {
                    var deficit = threshold - primaryQuestions.Count;
                    var primaryIds = primaryQuestions.Select(q => q.Id).ToList();

                    // Sample backfill questions directly in PostgreSQL using RANDOM() without loading the entire DB table
                    var backfillQuestions = await context.ExamQuestions
                        .AsNoTracking()
                        .Where(q => q.Subject == subject && q.ExamYear != year && !primaryIds.Contains(q.Id))
                        .OrderBy(_ => EF.Functions.Random())
                        .Take(deficit)
                        .ToListAsync();

                    primaryQuestions.AddRange(backfillQuestions);
                }

                finalQuestions.AddRange(primaryQuestions);
            }

            return finalQuestions;
        }

        public async Task<IEnumerable<ExamQuestion>> GetRandomQuickTestQuestionsAsync(
            IEnumerable<string> subjects,
            int totalQuestions,
            CancellationToken cancellationToken = default)
        {
            var subjectsEnumList = new List<ExamSubject>();
            foreach (var s in subjects)
            {
                var parsedSubject = ExamSubjectExtensions.ToExamSubject(s);
                if (parsedSubject.HasValue && !subjectsEnumList.Contains(parsedSubject.Value))
                {
                    subjectsEnumList.Add(parsedSubject.Value);
                }
            }

            if (subjectsEnumList.Count == 0 || totalQuestions <= 0)
            {
                return [];
            }

            // Shuffle subject order before distributing remainders so no single subject is always favored
            var orderedSubjects = subjectsEnumList.OrderBy(_ => Random.Shared.Next()).ToList();
            var baseCount = totalQuestions / orderedSubjects.Count;
            var remainder = totalQuestions % orderedSubjects.Count;

            var selectedQuestions = new List<ExamQuestion>();
            var selectedIds = new HashSet<Guid>();

            for (int i = 0; i < orderedSubjects.Count; i++)
            {
                var subject = orderedSubjects[i];
                var quota = baseCount + (i < remainder ? 1 : 0);
                if (quota <= 0) continue;

                // Sample random questions across ALL available years for this subject
                var batch = await context.ExamQuestions
                    .AsNoTracking()
                    .Where(q => q.Subject == subject)
                    .OrderBy(_ => EF.Functions.Random())
                    .Take(quota)
                    .ToListAsync(cancellationToken);

                foreach (var q in batch)
                {
                    if (selectedIds.Add(q.Id))
                    {
                        selectedQuestions.Add(q);
                    }
                }
            }

            // Backfill if any selected subject had fewer questions than its quota
            if (selectedQuestions.Count < totalQuestions)
            {
                var deficit = totalQuestions - selectedQuestions.Count;
                var existingIdsList = selectedIds.ToList();

                var backfill = await context.ExamQuestions
                    .AsNoTracking()
                    .Where(q => orderedSubjects.Contains(q.Subject) && !existingIdsList.Contains(q.Id))
                    .OrderBy(_ => EF.Functions.Random())
                    .Take(deficit)
                    .ToListAsync(cancellationToken);

                foreach (var q in backfill)
                {
                    if (selectedIds.Add(q.Id))
                    {
                        selectedQuestions.Add(q);
                    }
                }
            }

            // Shuffle all selected questions so subjects are mixed randomly throughout the quick test
            return selectedQuestions.OrderBy(_ => Random.Shared.Next()).ToList();
        }

        public async Task<IEnumerable<ExamQuestion>> GetByIdsAsync(IEnumerable<Guid> ids)
        {
            return await context.ExamQuestions
                .AsNoTracking()
                .Where(q => ids.Contains(q.Id))
                .ToListAsync();
        }

        public async Task<bool> ExistsAsync(ExamSubject subject, int year, IEnumerable<string> examTypes, CancellationToken cancellationToken = default)
        {
            var typesList = examTypes.ToList();
            return await context.ExamQuestions
                .AnyAsync(q => q.Subject == subject && q.ExamYear == year && typesList.Contains(q.ExamType),
                    cancellationToken);
        }

        public async Task<int> AddRangeAsync(IEnumerable<ExamQuestion> questions, CancellationToken cancellationToken = default)
        {
            var list = questions.ToList();
            if (list.Count == 0) return 0;

            await context.ExamQuestions.AddRangeAsync(list, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return list.Count;
        }

        public async Task<HashSet<(int AlocId, string ExamType)>> GetExistingAlocPairsAsync(IEnumerable<int> alocIds, IEnumerable<string> examTypes, CancellationToken cancellationToken = default)
        {
            var alocList = alocIds.ToList();
            var typesList = examTypes.Distinct().ToList();

            var pairs = await context.ExamQuestions
                .Where(q => alocList.Contains(q.AlocId) && typesList.Contains(q.ExamType))
                .Select(q => new { q.AlocId, q.ExamType })
                .ToListAsync(cancellationToken);

            return pairs.Select(p => (p.AlocId, p.ExamType)).ToHashSet();
        }
    }
}
