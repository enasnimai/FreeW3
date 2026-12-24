namespace TransparentBrowser;

public enum RequestDecision { Monitor, Prompt, AllowRemembered, BlockRemembered }

/// <summary>Bepaalt wat er met een verzoek gebeurt. Bevat bewust geen UI- of WebView2-code.</summary>
public static class RequestPolicy
{
    public static RequestDecision Decide(
        PermissionStore permissions, string ruleKey, bool strictMode)
    {
        // Een onthouden blokkering geldt altijd, ook buiten de Expertmodus.
        if (permissions.TryGet(ruleKey, out var allowed))
        {
            if (!allowed) return RequestDecision.BlockRemembered;
            return strictMode ? RequestDecision.AllowRemembered : RequestDecision.Monitor;
        }
        // Gewone modus laat alles door en toont het in het logvenster; alleen de Expertmodus wacht op toestemming.
        return strictMode ? RequestDecision.Prompt : RequestDecision.Monitor;
    }
}
