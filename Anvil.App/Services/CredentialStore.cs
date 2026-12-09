using System;
using System.Linq;
using Microsoft.Extensions.Logging;
using Windows.Security.Credentials;

namespace Anvil.Services
{
	/// <summary>
	/// <see cref="ICredentialStore"/> over Windows Credential Manager (<see cref="PasswordVault"/>, the user's own vault -
	/// visible under Control Panel -> Credential Manager -> Web Credentials). Holds the NOAA Weather Wire password only.
	/// </summary>
	/// <remarks>Important: <see cref="PasswordVault"/> throws for a resource it doesn't hold - every call swallows that into
	/// "nothing saved", as the interface promises. Any OTHER failure is logged with the resource name and the error
	/// code only: never the user name or the password.</remarks>
	public sealed class CredentialStore : ICredentialStore
	{
		// What PasswordVault throws for "nothing saved under that name" (ERROR_NOT_FOUND): normal, not worth a log line.
		private const int NotFound = unchecked((int)0x80070490);

		private readonly ILogger<CredentialStore> _logger;

		public CredentialStore(ILogger<CredentialStore> logger) => _logger = logger;

		public string? Read(string resource, string user)
		{
			try
			{
				var credential = new PasswordVault().Retrieve(resource, user);
				credential.RetrievePassword();
				return string.IsNullOrEmpty(credential.Password) ? null : credential.Password;
			}
			catch (Exception ex)
			{
				LogUnlessNotFound(ex, "read", resource);
				return null;
			}
		}

		public bool Write(string resource, string user, string password)
		{
			try
			{
				new PasswordVault().Add(new PasswordCredential(resource, user, password));
				return true;
			}
			catch (Exception ex)
			{
				LogUnlessNotFound(ex, "save", resource);
				return false;
			}
		}

		public void Delete(string resource)
		{
			try
			{
				var vault = new PasswordVault();
				foreach (var credential in vault.FindAllByResource(resource).ToList()) { vault.Remove(credential); }
			}
			catch (Exception ex)
			{
				// Nothing saved under it - nothing to forget.
				LogUnlessNotFound(ex, "delete", resource);
			}
		}

		// The exception TYPE and code only: its message could in principle quote what was passed in.
		private void LogUnlessNotFound(Exception ex, string action, string resource)
		{
			if (ex.HResult == NotFound) return;
			_logger.LogWarning("Credential store: could not {Action} {Resource} ({Error}, 0x{Code:X8})",
				action, resource, ex.GetType().Name, ex.HResult);
		}
	}
}
