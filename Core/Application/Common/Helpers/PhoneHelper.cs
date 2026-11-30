using System.Linq;

namespace Trailblazers.Backend.Core.Application.Common.Helpers
{
	public static class PhoneHelper
	{
		public const string SyntheticEmailDomain = "student.trailblazer-academy.com";

		/// <summary>
		/// Normalizes Nigerian and international phone numbers into standard local format (11 digits e.g. 08012345678)
		/// or cleaned digits for international numbers.
		/// </summary>
		public static string Normalize(string? phone)
		{
			if (string.IsNullOrWhiteSpace(phone))
				return string.Empty;

			var digits = new string(phone.Where(char.IsDigit).ToArray());

			// Handle Nigerian country code prefix: +234 or 234
			if (digits.StartsWith("234") && digits.Length == 13)
			{
				return "0" + digits[3..];
			}

			// Handle 10-digit number missing leading 0 (e.g. 8012345678)
			if (digits.Length == 10 && !digits.StartsWith("0"))
			{
				return "0" + digits;
			}

			return digits;
		}

		/// <summary>
		/// Returns true if the identifier appears to be a phone number rather than an email address.
		/// </summary>
		public static bool IsPhoneNumber(string? identifier)
		{
			if (string.IsNullOrWhiteSpace(identifier))
				return false;

			var trimmed = identifier.Trim();
			if (trimmed.Contains('@'))
				return false;

			var digitCount = trimmed.Count(char.IsDigit);
			// Valid phone number if mostly digits and length between 7 and 15
			return digitCount >= 7 && digitCount <= 15 && digitCount >= trimmed.Length - 4;
		}

		/// <summary>
		/// Generates a deterministic synthetic student email for a phone-only student.
		/// </summary>
		public static string GetSyntheticEmail(string? phone)
		{
			var normalized = Normalize(phone);
			if (string.IsNullOrWhiteSpace(normalized))
			{
				normalized = "student";
			}
			return $"{normalized}@{SyntheticEmailDomain}";
		}

		/// <summary>
		/// Determines whether an email address is an internal synthetic alias for a phone-only student.
		/// </summary>
		public static bool IsSyntheticEmail(string? email)
		{
			if (string.IsNullOrWhiteSpace(email))
				return false;

			return email.Trim().EndsWith($"@{SyntheticEmailDomain}", System.StringComparison.OrdinalIgnoreCase);
		}
	}
}
