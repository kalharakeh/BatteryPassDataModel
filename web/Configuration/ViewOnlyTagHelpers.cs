// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Encodings.Web;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace BatteryPassWeb.Configuration;

/// <summary>
/// The team's pages for "Team (view only)" (decision 149). A form that sends a change is left out, unless the page marks it
/// <see cref="Keep"/> because it shows values (an editor, the live values, a model's answers): then its fields are shown
/// disabled and its buttons and file pickers are left out. The dialogs that only change something, and the buttons that
/// open them, are left out; and so are the links to pages only the team opens. The server refuses the changes anyway (<see cref="TeamPolicies"/>); this keeps the pages honest.
/// </summary>
public static class ViewOnlyPages
{
    // Decision 149 (Battery Pass) - Kassem Al-Harakeh.
    /// <summary>The mark on a form that was turned off, inside which nothing can be typed or sent.</summary>
    public const string Mark = "data-view-only";

    /// <summary>The attribute that keeps a form for "Team (view only)", read-only, because it shows values.</summary>
    public const string Keep = "data-view-only-keep";

    /// <summary>How many forms the page left out so far, so a dialog knows whether its forms went.</summary>
    internal const string LeftOutKey = "bp-view-only-left-out";

    internal static int LeftOut(ViewContext view) => view.HttpContext.Items[LeftOutKey] as int? ?? 0;

    /// <summary>The forms anyone signed in may still send: the light or dark look, logging out and their own account.</summary>
    public static IReadOnlyList<string> OwnForms { get; } = ["/theme", "/login/logout", "/account"];

    /// <summary>The team's pages that only make something, which "Team (view only)" doesn't open.</summary>
    public static IReadOnlyList<string> TeamOnlyPages { get; } =
        ["/admin/batteries/new", "/admin/batteries/registry-ids", "/admin/product-data-load", "/admin/clusters?tab=api-token-management", "/admin/clusters?tab=api-tokens", "/cluster-admin", "/help/samples/"];

    public static bool IsOn(ViewContext? view)
    {
        var user = view?.HttpContext.User;
        if (AccessControlService.IsTeamViewer(user))
        {
            return true;
        }

        if (view is null || !AccessControlService.IsTeamMember(user))
        {
            return false;
        }

        // A "Team member" (decision 149a) reads the team's pages only, and acts on the customer admins' pages: the page's own
        // rule tells which. A page with no such rule counts as a team page, so the member is held back when in doubt.
        return !IsCustomerAdminPage(view.HttpContext);
    }

    /// <summary>A page under the cluster admins' rule (<see cref="TeamPolicies.ClusterAdminOrAdmin"/>).</summary>
    public static bool IsCustomerAdminPage(HttpContext http) =>
        http.GetEndpoint()?.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
            .Any(data => data.Policy == TeamPolicies.ClusterAdminOrAdmin) == true;

    /// <summary>A link left out for this person: a team-only page, but the customer admins' pages stay for a team member (decision 149a).</summary>
    public static bool HidesLink(ViewContext view, string? href) =>
        IsTeamOnlyPage(href)
        && !(AccessControlService.IsTeamMember(view.HttpContext.User) && href!.StartsWith("/cluster-admin", StringComparison.OrdinalIgnoreCase));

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

/// <summary>
/// A form that sends a change, for "Team (view only)": left out, or, marked <see cref="ViewOnlyPages.Keep"/>, kept with no
/// address to send to and every field disabled (<see cref="ViewOnlyControlTagHelper"/>).
/// </summary>
[HtmlTargetElement("form")]
public sealed class ViewOnlyFormTagHelper : TagHelper
{
    // Battery Pass: Kassem Al-Harakeh's view-only form.
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    /// <summary>After the framework's own form helper, which adds the antiforgery field.</summary>
    public override int Order => 1000;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);
        if (!ViewOnlyPages.IsOn(ViewContext)
            || !string.Equals(ViewOnlyPages.Text(context, "method"), "post", StringComparison.OrdinalIgnoreCase)
            || ViewOnlyPages.IsOwnForm(ViewOnlyPages.Text(context, "action")))
        {
            return;
        }

        if (!context.AllAttributes.ContainsName(ViewOnlyPages.Keep))
        {
            ViewContext.HttpContext.Items[ViewOnlyPages.LeftOutKey] = ViewOnlyPages.LeftOut(ViewContext) + 1;
            output.SuppressOutput();
            return;
        }

        output.Attributes.RemoveAll("method");
        output.Attributes.RemoveAll("action");
        output.Attributes.RemoveAll("enctype");
        output.Attributes.SetAttribute(ViewOnlyPages.Mark, string.Empty);
        // Its fields, partial views' too, are drawn now, while the page says they are in a kept form: shown disabled.
        var items = ViewContext.HttpContext.Items;
        items[ViewOnlyPages.Mark] = (items[ViewOnlyPages.Mark] as int? ?? 0) + 1;
        try
        {
            // Not the cached content: the framework's end-of-form helper drew it already, before this flag was set.
            output.Content.SetHtmlContent(await output.GetChildContentAsync(useCachedResult: false));
        }
        finally
        {
            items[ViewOnlyPages.Mark] = (items[ViewOnlyPages.Mark] as int? ?? 1) - 1;
        }

        var classes = ViewOnlyPages.Text(context, "class");
        output.Attributes.SetAttribute("class", string.IsNullOrEmpty(classes) ? "bp-view-only" : classes + " bp-view-only");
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

        var before = ViewOnlyPages.LeftOut(ViewContext);
        var content = await output.GetChildContentAsync();
        if (ViewOnlyPages.LeftOut(ViewContext) > before || content.GetContent().Contains(ViewOnlyPages.Mark, StringComparison.Ordinal))
        {
            output.SuppressOutput();
        }
    }
}

/// <summary>
/// For "Team (view only)": a field of a kept form (inside it, or tied to it with form="…") is shown disabled, and its
/// buttons and file pickers are left out. Fields of the search and filter forms, and of the person's own forms, stay.
/// </summary>
[HtmlTargetElement("input")]
[HtmlTargetElement("select")]
[HtmlTargetElement("textarea")]
[HtmlTargetElement("button")]
[HtmlTargetElement("label", Attributes = "class")]
[HtmlTargetElement("button", Attributes = "data-void-id")]
[HtmlTargetElement("button", Attributes = "data-void-unused")]
public sealed class ViewOnlyControlTagHelper : TagHelper
{
    // Battery Pass (Kassem Al-Harakeh): the values stay, nothing can be typed, chosen, uploaded or sent.
    private static readonly string[] Actions = ["submit", "button", "reset", "file", "image"];

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    /// <summary>After the framework's own field helpers.</summary>
    public override int Order => 1000;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);
        if (!ViewOnlyPages.IsOn(ViewContext))
        {
            return;
        }

        // The buttons that start voiding battery IDs only change something, wherever they are.
        if (output.TagName == "button" && (context.AllAttributes.ContainsName("data-void-id") || context.AllAttributes.ContainsName("data-void-unused")))
        {
            output.SuppressOutput();
            return;
        }

        var inKeptForm = ViewContext.HttpContext.Items[ViewOnlyPages.Mark] is > 0;
        if (!(inKeptForm || context.AllAttributes.ContainsName("form")))
        {
            return;
        }

        // The "Choose file" label around a file picker.
        if (output.TagName == "label")
        {
            if (!(ViewOnlyPages.Text(context, "class") ?? string.Empty).Contains("bp-document-smart-upload", StringComparison.Ordinal))
            {
                return;
            }

            output.SuppressOutput();
            return;
        }

        var type = ViewOnlyPages.Text(context, "type")?.Trim().ToLowerInvariant();
        // The buttons that move between an editor's sections only show something: they stay.
        if (output.TagName == "button" && context.AllAttributes.ContainsName("data-section-target"))
        {
            return;
        }

        if (output.TagName == "button" || (output.TagName == "input" && Actions.Contains(type)))
        {
            output.SuppressOutput();
            return;
        }

        if (type != "hidden")
        {
            output.Attributes.SetAttribute("disabled", "disabled");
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
        if (!ViewOnlyPages.IsOn(ViewContext) || !ViewOnlyPages.HidesLink(ViewContext, ViewOnlyPages.Text(context, "href")))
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
