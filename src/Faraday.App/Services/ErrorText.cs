using System.Runtime.InteropServices;
using Faraday.Core;
using Faraday.Infrastructure.Nams;
using Relate.Net;

namespace Faraday.App.Services;

public static class ErrorText
{
    /// <summary>A one-line explanation of an exception; the full detail goes to the debug log / logcat.</summary>
    public static string Describe(Exception ex)
    {
        Console.Error.WriteLine($"Faraday: {ex}");
        return ex switch
        {
            NotConfiguredException => ex.Message,
            NamsException => ex.Message,
            HttpRequestException => "No connection. Check the network and try again.",
            System.ClientModel.ClientResultException { Status: 429 } quota when quota.Message.Contains("insufficient_quota") =>
                "The OpenAI account is out of credit (insufficient_quota). Top it up and try again.",
            System.ClientModel.ClientResultException { Status: 401 } => "OpenAI refused the API key (401). Check it under Settings.",
            System.ClientModel.ClientResultException openAI => $"OpenAI error {openAI.Status}: {openAI.Message}",
            RelateException re => $"{re.Message} [{re.Code}]",
            DllNotFoundException or PlatformNotSupportedException or BadImageFormatException or TypeInitializationException =>
                $"{ex.GetType().Name}: {ex.GetBaseException().Message} (no relate native library for {RuntimeInformation.RuntimeIdentifier})",
            _ => $"{ex.GetType().Name}: {ex.Message}",
        };
    }
}
