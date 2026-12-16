// ToggleWear Mini: a small storefront that shows how to use LaunchDarkly
// feature flags and targeting from .NET (this file) and from JavaScript
// in the browser (wwwroot/js/app.js).
//
// What to look for in this file:
//   1. Connecting to LaunchDarkly      -> "Connect to LaunchDarkly" below
//   2. Building a context              -> BuildContext()
//   3. Evaluating a flag for a context -> GetProducts()
//   4. Sending a custom event          -> AddToCart()

using DotEnv.Core;
using LaunchDarkly.Sdk;
using LaunchDarkly.Sdk.Server;

// The port the site runs on.
const int Port = 3000;

// ---------------------------------------------------------------------------
// Sample data
// ---------------------------------------------------------------------------

// The people you can "shop as". Each one becomes a LaunchDarkly context.
// Role and Tier are the attributes the targeting rules look at.
//   Role: "shopper", "beta" or "developer"
//   Tier: "none", "gold" or "platinum"
Shopper[] shoppers =
[
    new("guest",          "Guest",          "shopper",   "none",     true),
    new("alex-rivera",    "Alex Rivera",    "shopper",   "gold",     false),
    new("diane-whitaker", "Diane Whitaker", "shopper",   "platinum", false),
    new("megan-caldwell", "Megan Caldwell", "beta",      "none",     false),
    new("chris-donovan",  "Chris Donovan",  "developer", "none",     false),
];

// Price is in whole US dollars.
// EarlyAccess means the product is part of the "early access drop".
Product[] products =
[
    new("ToggleWear Hoodie",  68, "hoodie.webp",     true),
    new("ToggleWear Tee",     34, "tee.webp",        true),
    new("Bucket Hat",         34, "bucket-hat.webp", true),
    new("Checkerboard Socks", 18, "socks.webp",      true),
    new("ToggleWear Cap",     32, "cap.webp",        false),
    new("Enamel Mug Set",     28, "mugs.webp",       false),
    new("Sticker Pack",       12, "stickers.webp",   false),
    new("Canvas Tote",        24, "tote.webp",       false),
];

// ---------------------------------------------------------------------------
// LaunchDarkly
// ---------------------------------------------------------------------------

// Reads a key from the environment. If the key is missing, this prints a
// message and stops the app.
string ReadKey(string name)
{
    var value = Environment.GetEnvironmentVariable(name);
    if (value == null)
    {
        Console.Error.WriteLine($"{name} is not set. Add it to the .env file, or set it as an environment variable.");
        Environment.Exit(1);
    }
    return value;
}

// Read LD_SDK_KEY and LD_CLIENT_KEY from a .env file, if there is one.
// Environment variables work too, and win if both are set.
new EnvLoader().Load();
var sdkKey = ReadKey("LD_SDK_KEY");
var clientSideId = ReadKey("LD_CLIENT_KEY");

// Connect to LaunchDarkly. Create one client and share it for the life
// of the app. It keeps a streaming connection open, so flag changes
// arrive within moments and every evaluation uses the latest rules.
//
// This waits up to 5 seconds for the first set of flag data.
var config = Configuration.Builder(sdkKey)
    .StartWaitTime(TimeSpan.FromSeconds(5))
    .Build();
var client = new LdClient(config);

if (client.Initialized)
{
    Console.WriteLine("LaunchDarkly SDK successfully initialized!");
}
else
{
    Console.Error.WriteLine("LaunchDarkly SDK failed to initialize. Flags will use fallback values.");
}

// Note: the .NET SDK can also tell you when a flag changes, with
// client.FlagTracker.FlagChanged. This app does not need it: the client
// always holds the latest flag data, so each request evaluates the current
// rules. The browser listens for changes instead (see wwwroot/js/app.js).

// A context tells LaunchDarkly who a flag is being evaluated for.
// Targeting rules match on its attributes (here: role and tier).
// The browser builds the same context in wwwroot/js/app.js.
Context BuildContext(Shopper shopper)
{
    return Context.Builder(shopper.Key)
        .Kind("user")
        .Name(shopper.Name)
        .Anonymous(shopper.Anonymous)
        .Set("role", shopper.Role)
        .Set("tier", shopper.Tier)
        .Build();
}

// ---------------------------------------------------------------------------
// Routes
// ---------------------------------------------------------------------------

// GET /api/config
// Gives the browser what it needs to start the JavaScript SDK.
// The client-side ID is safe to share with browsers. The SDK key is not.
object GetConfig()
{
    return new { clientSideId, shoppers };
}

// Finds the shopper the browser asked for. Falls back to the guest.
Shopper FindShopper(string? key)
{
    return shoppers.FirstOrDefault(each => each.Key == key) ?? shoppers[0];
}

// GET /api/products?shopper=alex-rivera
// Evaluates the memberPricing flag in .NET for the chosen shopper.
object GetProducts(string? shopper)
{
    var context = BuildContext(FindShopper(shopper));

    // Evaluate the flag. The last argument is the fallback value, used when
    // the flag does not exist or LaunchDarkly cannot be reached.
    //
    // BoolVariation() gives only the value. BoolVariationDetail() also
    // gives the reason for the value, such as which rule matched.
    var detail = client.BoolVariationDetail("memberPricing", context, false);
    var memberPricing = detail.Value;

    var pricedProducts = products.Select(product => new
    {
        name = product.Name,
        price = product.Price,
        // Members get 15% off, rounded to the nearest dollar.
        // memberPrice is null when there is no discount.
        memberPrice = memberPricing ? (int?)Math.Round(product.Price * 0.85, MidpointRounding.AwayFromZero) : null,
        image = product.Image,
        earlyAccess = product.EarlyAccess,
    });

    return new { memberPricing, memberPricingReason = detail.Reason, products = pricedProducts };
}

// POST /api/cart?shopper=alex-rivera&product=Bucket%20Hat
// Sends a custom event to LaunchDarkly. Metrics count these events, so
// you can measure what a flag change does to your shoppers.
object AddToCart(string? shopper, string? product)
{
    var context = BuildContext(FindShopper(shopper));
    product ??= "";

    // "add-to-cart" is the event key. A metric in LaunchDarkly listens for
    // this key. The data is optional and can be any JSON.
    client.Track("add-to-cart", context, LdValue.BuildObject().Add("product", product).Build());

    return new { @event = "add-to-cart", product };
}

// ---------------------------------------------------------------------------
// Start up
// ---------------------------------------------------------------------------

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.Urls.Add($"http://0.0.0.0:{Port}");

app.MapGet("/api/config", GetConfig);
app.MapGet("/api/products", GetProducts);
app.MapPost("/api/cart", AddToCart);

// Everything else is a plain file from the wwwroot folder. The header tells
// browsers to check for a newer copy every time, so your edits always
// show up.
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache",
});

// ASP.NET Core calls this when the server is listening.
app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine($"ToggleWear Mini is running at http://localhost:{Port}");
});

// Run the server until you press Ctrl+C. This fails if another program is
// using the port.
try
{
    app.Run();
}
catch (IOException error)
{
    Console.Error.WriteLine($"Could not start the server on port {Port}: {error.Message}");
    Environment.Exit(1);
}

// Send any analytics events that are still waiting, then disconnect.
client.Dispose();
Console.WriteLine("Service closed successfully");

// ---------------------------------------------------------------------------
// The shapes of the sample data
// ---------------------------------------------------------------------------

record Shopper(string Key, string Name, string Role, string Tier, bool Anonymous);

record Product(string Name, int Price, string Image, bool EarlyAccess);
