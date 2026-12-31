using ErpCore.Infrastructure.Email;

namespace ErpCore.Modules.Identity.Application;

/// <summary>Takes a message of an anonymous account page and sends it after the answer; a failed send is logged and reaches no page.</summary>
internal interface IAccountMailQueue
{
    void Post(EmailMessage message);
}
