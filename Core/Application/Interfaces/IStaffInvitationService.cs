using Trailblazers.Backend.Core.Application.Features.Staff.Dtos;

namespace Trailblazers.Backend.Core.Application.Interfaces
{
    public interface IStaffInvitationService
    {
        Task<StaffInvitationDto> InviteStaffAsync(
            InviteStaffRequestDto request,
            Guid invitedByUserId,
            string invitedByUserName,
            CancellationToken cancellationToken = default);

        Task<StaffInvitationDto> InviteStudentAsync(
            string? email,
            string fullName,
            string targetExam,
            Guid invitedByUserId,
            string invitedByUserName,
            string? phoneNumber = null,
            CancellationToken cancellationToken = default);

        Task<ValidateInvitationResponseDto> ValidateInvitationAsync(
            string token,
            string email,
            CancellationToken cancellationToken = default);

        Task<(bool Succeeded, string? Error, StaffAuthResultDto? AuthResult)> AcceptInvitationAsync(
            AcceptInvitationRequestDto request,
            CancellationToken cancellationToken = default);

        Task<ResendInvitationResponseDto> ResendInvitationAsync(
            Guid invitationId,
            Guid requestedByUserId,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteInvitationAsync(
            Guid invitationId,
            Guid requestedByUserId,
            CancellationToken cancellationToken = default);
    }

    public class StaffAuthResultDto
    {
        public string Token { get; set; } = string.Empty;
        public string RefreshToken { get; set; } = string.Empty;
        public Guid UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public StaffUserDto User { get; set; } = new();
    }

    public class StaffUserDto
    {
        public Guid Id { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }
}
