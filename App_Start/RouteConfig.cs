using System.Web.Mvc;
using System.Web.Routing;

namespace Seonyx.Web
{
    public class RouteConfig
    {
        public static void RegisterRoutes(RouteCollection routes)
        {
            routes.IgnoreRoute("{resource}.axd/{*pathInfo}");

            // Admin routes
            routes.MapRoute(
                name: "AdminLogin",
                url: "admin/login",
                defaults: new { controller = "Admin", action = "Login" }
            );

            routes.MapRoute(
                name: "AdminLogout",
                url: "admin/logout",
                defaults: new { controller = "Admin", action = "Logout" }
            );

            routes.MapRoute(
                name: "AdminPages",
                url: "admin/pages/{action}/{id}",
                defaults: new { controller = "Admin", action = "Pages", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "AdminAuthors",
                url: "admin/authors/{action}/{id}",
                defaults: new { controller = "Admin", action = "Authors", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "AdminBooks",
                url: "admin/books/{action}/{id}",
                defaults: new { controller = "Admin", action = "Books", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "AdminContentBlocks",
                url: "admin/contentblocks/{action}/{id}",
                defaults: new { controller = "Admin", action = "ContentBlocks", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "AdminContactSubmissions",
                url: "admin/submissions/{action}/{id}",
                defaults: new { controller = "Admin", action = "Submissions", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "AdminSettings",
                url: "admin/settings",
                defaults: new { controller = "Admin", action = "Settings" }
            );

            // Book Editor routes (must be before generic Admin route)
            routes.MapRoute(
                name: "BookEditorProjects",
                url: "admin/bookeditor/projects/{action}/{id}",
                defaults: new { controller = "BookProject", action = "Index", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "BookEditorFiles",
                url: "admin/bookeditor/files/{action}/{id}",
                defaults: new { controller = "FileUpload", action = "Index", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "BookEditorEditor",
                url: "admin/bookeditor/editor/{action}/{id}",
                defaults: new { controller = "Editor", action = "Index", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "BookEditorExport",
                url: "admin/bookeditor/export/{action}/{id}",
                defaults: new { controller = "Export", action = "Index", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "BookEditorImportLog",
                url: "admin/bookeditor/importlog/{action}/{id}",
                defaults: new { controller = "ImportLog", action = "Index", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "BookEditorDraft",
                url: "admin/bookeditor/draft/{action}/{id}",
                defaults: new { controller = "Draft", action = "Diff", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "BookEditorChapters",
                url: "admin/bookeditor/chapters/{action}/{id}",
                defaults: new { controller = "Chapter", action = "Index", id = UrlParameter.Optional }
            );

            routes.MapRoute(
                name: "BookEditorCharacters",
                url: "admin/bookeditor/characters/{action}/{id}",
                defaults: new { controller = "Character", action = "Index", id = UrlParameter.Optional }
            );

            // Session-free progress polling endpoint (must be before generic Admin route)
            routes.MapRoute(
                name: "BookEditorImportProgress",
                url: "admin/bookeditor/importprogress/{action}",
                defaults: new { controller = "ImportProgress", action = "Status" }
            );

            routes.MapRoute(
                name: "Admin",
                url: "admin/{action}/{id}",
                defaults: new { controller = "Admin", action = "Dashboard", id = UrlParameter.Optional }
            );

            // Author profile route
            routes.MapRoute(
                name: "AuthorProfile",
                url: "literary-agency/authors/{slug}",
                defaults: new { controller = "LiteraryAgency", action = "Author" }
            );

            // Book detail route
            routes.MapRoute(
                name: "BookDetail",
                url: "literary-agency/books/{slug}",
                defaults: new { controller = "LiteraryAgency", action = "Book" }
            );

            // Contact sub-routes (must be before the bare Contact route)
            routes.MapRoute(
                name: "ContactSuccess",
                url: "contact/success",
                defaults: new { controller = "Contact", action = "Success" }
            );

            routes.MapRoute(
                name: "ContactCancel",
                url: "contact/cancel",
                defaults: new { controller = "Contact", action = "Cancel" }
            );

            // Stripe webhook (no auth, no antiforgery -- signature-verified internally)
            routes.MapRoute(
                name: "StripeWebhook",
                url: "api/stripe/webhook",
                defaults: new { controller = "StripeWebhook", action = "Receive" }
            );

            // Legal pages
            routes.MapRoute(
                name: "PrivacyPolicy",
                url: "privacy-policy",
                defaults: new { controller = "Legal", action = "PrivacyPolicy" }
            );

            routes.MapRoute(
                name: "TermsAndConditions",
                url: "terms-and-conditions",
                defaults: new { controller = "Legal", action = "TermsAndConditions" }
            );

            routes.MapRoute(
                name: "Cookies",
                url: "cookies",
                defaults: new { controller = "Legal", action = "Cookies" }
            );

            // Contact route
            routes.MapRoute(
                name: "Contact",
                url: "contact",
                defaults: new { controller = "Contact", action = "Index" }
            );

            // About route
            routes.MapRoute(
                name: "About",
                url: "about",
                defaults: new { controller = "Home", action = "About" }
            );

            // Home page
            routes.MapRoute(
                name: "Default",
                url: "",
                defaults: new { controller = "Home", action = "Index" }
            );

            // Division route (e.g., /techwrite, /literary-agency)
            routes.MapRoute(
                name: "Division",
                url: "{divisionSlug}",
                defaults: new { controller = "Division", action = "Index" },
                constraints: new { divisionSlug = @"^(?!admin|contact|content|scripts|about|api|privacy-policy|terms-and-conditions|cookies).*" }
            );

            // Division page route (e.g., /techwrite/services)
            routes.MapRoute(
                name: "DivisionPage",
                url: "{divisionSlug}/{pageSlug}",
                defaults: new { controller = "Page", action = "Index" }
            );
        }
    }
}
