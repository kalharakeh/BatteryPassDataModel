// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Encodings.Web;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace BatteryPassWeb.Configuration;

/// <summary>
/// The team's pages for "Team (view only)" (decision 149): every form that sends a change is turned off, its values still
/// shown; the dialogs that only change something, and the buttons that open them, are left out; and so are the links to
/// pages only the team opens. The server refuses the changes anyway (<see cref="TeamPolicies"/>); this keeps the pages honest.
/// </summary>
public static class ViewOnlyPages
{
    // Decision 149 (Battery Pass) - Kassem Al-Harakeh.
    /// <summary>The mark on a form that was turned off, inside which nothing can be typed or sent.</summary>
    public const string Mark = "data-view-only";

    /// <summary>The forms anyone signed in may still send: the light or dark look, logging out and their own account.</summary>
    public static IReadOnlyList<string> OwnForms { get; } = ["/theme", "/login/logout", "/account"];

    /// <summary>The team's pages that only make something, which "Team (view only)" doesn't open.</summary>
    public static IReadOnlyList<string> TeamOnlyPages { get; } =
        ["/admin/batteries/new", "/admin/batteries/registry-ids", "/admin/product-data-load", "/admin/clusters?tab=api-token-management", "/admin/clusters?tab=api-tokens", "/cluster-admin", "/help/samples/"];

    public static bool IsOn(ViewContext? view) => AccessControlService.IsTeamViewer(view?.HttpContext.User);

    public static bool IsOwnForm(string? action) =>
        action is { Length: > 0 } && OwnForms.Any(own => action.Equals(own, StringComparison.OrdinalIgnoreCase) || action.StartsWith(own + "/", StringComparison.OrdinalIgnoreCase) || action.StartsWith(own + "?", StringComparison.OrdinalIgnoreCase));

    public static bool IsTeamOnlyPage(string? href) =>
        href is { Length: > 0 } && TeamOnlyPages.Any(page => href.StartsWith(page, StringComparison.OrdinalIgnoreCase));

    /// <summary>An attribute's value as written in the page, whatever Razor made of it.</summary>
    public static string? Text(TagHelperContext context, string name)
    {
        ArgumentNullException.ThrowIfNull(context);
        switch (context.AllAttributes.TryGetAttribute(name, out var attribute) ? attribute.Value : null)
        {
            case null:
                return null;
            case string text:
                return text;
            case IHtmlContent html:
                using (var writer = new StringWriter())
                {
                    html.WriteTo(writer, HtmlEncoder.Default);
                    return System.Net.WebUtility.HtmlDecode(writer.ToString());
                }

            case var other:
                return other.ToString();
        }
    }
}

/// <summary>A form that sends a change, turned off for "Team (view only)": no address to send to, every field and button disabled.</summary>
[HtmlTargetElement("form")]
public sealed class ViewOnlyFormTagHelper : TagHelper
{
    // Battery Pass: Kassem Al-Harakeh's view-only form.
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    /// <summary>After the framework's own form helper, which adds the antiforgery field.</summary>
    public override int Order => 1000;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);
        if (!ViewOnlyPages.IsOn(ViewContext)
            || !string.Equals(ViewOnlyPages.Text(context, "method"), "post", StringComparison.OrdinalIgnoreCase)
            || ViewOnlyPages.IsOwnForm(ViewOnlyPages.Text(context, "action")))
        {
            return;
        }

        output.Attributes.RemoveAll("method");
        output.Attributes.RemoveAll("action");
        output.Attributes.RemoveAll("enctype");
        output.Attributes.SetAttribute(ViewOnlyPages.Mark, string.Empty);
        output.PreContent.AppendHtml("<fieldset class=\"bp-view-only\" disabled>");
        output.PostContent.AppendHtml("</fieldset>");
    }
}

/// <summary>For "Team (view only)": a dialog whose forms only change something is left out, and so is any button that opens a dialog.</summary>
[HtmlTargetElement("dialog")]
[HtmlTargetElement(Attributes = "data-open-dialog")]
public sealed class ViewOnlyDialogTagHelper : TagHelper
{
    // Battery Pass (Kassem Al Harakeh): the edit dialogs stay with the team.
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);
        if (!ViewOnlyPages.IsOn(ViewContext))
        {
            return;
        }

        if (context.AllAttributes.ContainsName("data-open-dialog"))
        {
            output.SuppressOutput();
            return;
        }

        var content = await output.GetChildContentAsync();
        if (content.GetContent().Contains(ViewOnlyPages.Mark, StringComparison.Ordinal))
        {
            output.SuppressOutput();
        }
    }
}

/// <summary>For "Team (view only)": no link to a page only the team opens (making a battery, the load, the API tokens); a link in a sentence keeps its words.</summary>
[HtmlTargetElement("a", Attributes = "[href^=/admin/batteries/new]")]
[HtmlTargetElement("a", Attributes = "[href^=/admin/batteries/registry-ids]")]
[HtmlTargetElement("a", Attributes = "[href^=/admin/product-data-load]")]
[HtmlTargetElement("a", Attributes = "[href^=/admin/clusters?tab=api-token]")]
[HtmlTargetElement("a", Attributes = "[href^=/cluster-admin]")]
[HtmlTargetElement("a", Attributes = "[href^=/help/samples/]")]
public sealed class ViewOnlyLinkTagHelper : TagHelper
{
    // Battery Pass, decision 149; K. Al-Harakeh.
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);
        if (!ViewOnlyPages.IsOn(ViewContext) || !ViewOnlyPages.IsTeamOnlyPage(ViewOnlyPages.Text(context, "href")))
        {
            return;
        }

        // A button-like link goes; a link in a sentence (Help, a release's next step) keeps its words, without the link.
        if (ViewOnlyPages.Text(context, "class")?.Contains("button", StringComparison.Ordinal) == true)
        {
            output.SuppressOutput();
        }
        else
        {
            output.TagName = null;
        }
    }
}
