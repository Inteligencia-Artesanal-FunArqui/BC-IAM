using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;
using OsitoPolar.IAM.Service.Domain.Model.Commands;
using OsitoPolar.IAM.Service.Domain.Repositories;
using OsitoPolar.IAM.Service.Domain.Services;
using OsitoPolar.IAM.Service.Infrastructure.External.Http;
using OsitoPolar.IAM.Service.Shared.Domain.Repositories;
using MassTransit;
using OsitoPolar.Shared.Events.Events;

namespace OsitoPolar.IAM.Service.Application.Internal.CommandServices;

/**
 * <summary>
 *     The user command service
 * </summary>
 * <remarks>
 *     This class is used to handle user commands
 * </remarks>
 */
public class UserCommandService(
    IUserRepository userRepository,
    ITokenService tokenService,
    IHashingService hashingService,
    IUnitOfWork unitOfWork,
    ITwoFactorService twoFactorService,
    INotificationsHttpFacade notificationsHttpFacade,
    IPublishEndpoint publishEndpoint,
    IUserRoleResolver roleResolver)
    : IUserCommandService
{
    /**
     * <summary>
     *     Handle sign in command
     * </summary>
     * <param name="command">The sign in command</param>
     * <returns>The authenticated user and the JWT token, or null token if 2FA setup is required</returns>
     */
    public async Task<(User user, string token)> Handle(SignInCommand command)
    {
        var user = await userRepository.FindByUsernameAsync(command.Username);

        if (user == null || !hashingService.VerifyPassword(command.Password, user.PasswordHash))
            throw new Exception("Invalid username or password");

        // Check if this is first login (no 2FA secret configured yet)
        if (string.IsNullOrEmpty(user.TwoFactorSecret))
        {

            // Generate 2FA secret and QR code for first-time setup
            var twoFactorSetup = twoFactorService.GenerateTwoFactorSecret(user.Username);

            // Save the secret to the user (but don't enable 2FA yet)
            user.BeginTwoFactorSetup(twoFactorSetup.Secret);
            userRepository.Update(user);
            await unitOfWork.CompleteAsync();


            // Return user with empty token (frontend will show QR code setup)
            return (user, string.Empty);
        }

        // Setup started but never confirmed: no token until a valid code is verified (setup is not skippable).
        // If 2FA is enabled, don't generate token yet (user must verify code)
        if (user.TwoFactorEnabled || user.TwoFactorSetupPending)
        {
            // Return user with empty token (frontend will prompt for 2FA code)
            return (user, string.Empty);
        }

        // 2FA is configured but disabled - allow login
        var token = tokenService.GenerateToken(user, await roleResolver.ResolveRoleAsync(user));
        return (user, token);
    }

    /**
     * <summary>
     *     Handle sign-up command
     * </summary>
     * <param name="command">The sign-up command</param>
     * <returns>A confirmation message on successful creation.</returns>
     */
    public async Task Handle(SignUpCommand command)
    {
        try
        {
        
            if (string.IsNullOrWhiteSpace(command.Username) || string.IsNullOrWhiteSpace(command.Password))
            {
                Console.WriteLine("[SignUp] ERROR: Username or password is empty");
                throw new ArgumentException("Username and password cannot be empty");
            }
            
            if (userRepository.ExistsByUsername(command.Username))
            {
                Console.WriteLine($"[SignUp] ERROR: Username {command.Username} already exists");
                throw new Exception($"Username {command.Username} is already taken");
            }

            var hashedPassword = hashingService.HashPassword(command.Password);
        
            var user = new User(command.Username, hashedPassword).RegisteredBySession(command.RegistrationSessionId);
    
            await userRepository.AddAsync(user);

            await unitOfWork.CompleteAsync();


            // Publish UserRegisteredEvent to RabbitMQ
            try
            {
                var userRegisteredEvent = new UserRegisteredEvent
                {
                    UserId = user.Id,
                    Username = user.Username,
                    Email = user.Username, // Assuming username is email
                    Role = string.IsNullOrWhiteSpace(command.Role) ? "Owner" : command.Role,
                    RegisteredAt = DateTime.UtcNow
                };

                await publishEndpoint.Publish(userRegisteredEvent);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SignUp] WARNING: Failed to publish UserRegisteredEvent: {ex.Message}");
                // Don't fail the signup if event publishing fails
            }
        }
        catch (Exception e)
        {
            Console.WriteLine($"[SignUp] EXCEPTION: {e.GetType().Name}: {e.Message}");
            throw new Exception("An error occurred while creating user.", e);
        }
    }

    /**
     * <summary>
     *     Handle verify two-factor command (for first-time setup or login with 2FA enabled)
     * </summary>
     * <param name="command">The verify two-factor command</param>
     * <returns>The authenticated user and the JWT token</returns>
     */
    public async Task<(User user, string token)> Handle(VerifyTwoFactorCommand command)
    {

        var user = await userRepository.FindByUsernameAsync(command.Username);
        if (user == null)
            throw new Exception("User not found");

        // Validate the 2FA code
        var isValid = twoFactorService.ValidateTwoFactorCode(user.TwoFactorSecret!, command.Code);
        if (!isValid)
        {
            Console.WriteLine($"[VerifyTwoFactor] Invalid 2FA code for {command.Username}");
            throw new Exception("Invalid 2FA code");
        }


        // If 2FA is not enabled yet, this is first-time setup - enable it
        if (!user.TwoFactorEnabled)
        {
            user.EnableTwoFactor();
            userRepository.Update(user);
            await unitOfWork.CompleteAsync();

            // Send 2FA setup confirmation email
            try
            {
                await notificationsHttpFacade.SendTemplatedEmailAsync(
                    to: user.Username,
                    toName: user.Username.Split('@')[0],
                    templateName: "TwoFactorSetup",
                    templateData: new Dictionary<string, object>
                    {
                        { "UserName", user.Username },
                        { "SetupDate", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss UTC") }
                    }
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[VerifyTwoFactor] Failed to send 2FA setup email: {ex.Message}");
                // Don't fail the request if email fails
            }
        }

        // Generate and return JWT token
        var token = tokenService.GenerateToken(user, await roleResolver.ResolveRoleAsync(user));

        return (user, token);
    }

    /**
     * <summary>
     *     Handle enable two-factor command (re-enable from settings)
     * </summary>
     * <param name="command">The enable two-factor command</param>
     * <returns>Task completion</returns>
     */
    public async Task Handle(EnableTwoFactorCommand command)
    {

        var user = await userRepository.FindByUsernameAsync(command.Username);
        if (user == null)
            throw new Exception("User not found");

        // Validate the 2FA code to ensure user still has access to their authenticator
        var isValid = twoFactorService.ValidateTwoFactorCode(user.TwoFactorSecret!, command.Code);
        if (!isValid)
        {
            Console.WriteLine($"[EnableTwoFactor] Invalid 2FA code for {command.Username}");
            throw new Exception("Invalid 2FA code");
        }

        // Enable 2FA
        user.EnableTwoFactor();
        userRepository.Update(user);
        await unitOfWork.CompleteAsync();

    }

    /**
     * <summary>
     *     Handle disable two-factor command (disable from settings)
     * </summary>
     * <param name="command">The disable two-factor command</param>
     * <returns>Task completion</returns>
     */
    public async Task Handle(DisableTwoFactorCommand command)
    {

        var user = await userRepository.FindByUsernameAsync(command.Username);
        if (user == null)
            throw new Exception("User not found");

        // Disable 2FA (keep the secret so user can re-enable easily)
        user.DisableTwoFactor();
        userRepository.Update(user);
        await unitOfWork.CompleteAsync();

    }
}
