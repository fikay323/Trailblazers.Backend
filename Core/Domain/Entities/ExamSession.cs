using Trailblazers.Backend.Core.Domain.Enums;

namespace Trailblazers.Backend.Core.Domain.Entities
{
    public class ExamSession
    {
        public Guid Id { get; private set; }
        public string StudentEmail { get; private set; }
        public int TargetYear { get; private set; }
        public ExamMode ExamMode { get; private set; }
        public int DurationMinutes { get; private set; }
        public List<string> SelectedSubjects { get; private set; }
        public DateTimeOffset StartTime { get; private set; }
        public DateTimeOffset EndTime { get; private set; }
        public bool IsCompleted { get; private set; }
        public int? Score { get; private set; }
        public List<Guid> AssignedQuestionIds { get; private set; }
        public List<StudentAnswer> Answers { get; private set; }

        private ExamSession()
        {
            StudentEmail = string.Empty;
            ExamMode = ExamMode.FullMock;
            DurationMinutes = 120;
            SelectedSubjects = [];
            AssignedQuestionIds = [];
            Answers = [];
        }

        public ExamSession(
            Guid id,
            string studentEmail,
            int targetYear,
            DateTimeOffset startTime,
            DateTimeOffset endTime,
            List<Guid>? assignedQuestionIds = null,
            List<StudentAnswer>? answers = null,
            ExamMode examMode = ExamMode.FullMock,
            int durationMinutes = 120,
            List<string>? selectedSubjects = null)
        {
            if (id == Guid.Empty)
                throw new ArgumentException("Id cannot be empty.", nameof(id));

            if (string.IsNullOrWhiteSpace(studentEmail))
                throw new ArgumentException("StudentEmail is required.", nameof(studentEmail));

            if (endTime <= startTime)
                throw new ArgumentException("EndTime must be after StartTime.", nameof(endTime));

            if (durationMinutes <= 0)
                throw new ArgumentOutOfRangeException(nameof(durationMinutes), "DurationMinutes must be positive.");

            Id = id;
            StudentEmail = studentEmail.Trim().ToLowerInvariant();
            TargetYear = targetYear;
            ExamMode = examMode;
            DurationMinutes = durationMinutes;
            SelectedSubjects = selectedSubjects ?? [];
            StartTime = startTime;
            EndTime = endTime;
            IsCompleted = false;
            Score = null;
            AssignedQuestionIds = assignedQuestionIds ?? [];
            Answers = answers ?? [];
        }

        public void CompleteSession(int calculatedScore)
        {
            if (IsCompleted)
                throw new InvalidOperationException("The session has already been completed.");

            if (calculatedScore < 0)
                throw new ArgumentOutOfRangeException(nameof(calculatedScore), "Calculated score cannot be negative.");

            Score = calculatedScore;
            IsCompleted = true;
        }

        public void Complete()
        {
            if (IsCompleted)
                throw new InvalidOperationException("The session has already been completed.");

            IsCompleted = true;
        }
    }
}
