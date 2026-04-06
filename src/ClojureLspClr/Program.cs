using ClojureLspClr.Lsp;

// Capture raw stdio streams before ClojureCLR init can write to them
var stdin = Console.OpenStandardInput();
var stdout = Console.OpenStandardOutput();

// Redirect Console.Out to stderr so ClojureCLR init messages don't corrupt LSP protocol
Console.SetOut(Console.Error);

// Pre-initialize ClojureCLR runtime
_ = clojure.clr.api.Clojure.var("clojure.core", "identity");

// Configure logging: read level from CLOJURE_LSP_LOG env var (off/messages/verbose)
var logEnv = Environment.GetEnvironmentVariable("CLOJURE_LSP_LOG") ?? "messages";
var logLevel = logEnv.ToLowerInvariant() switch
{
    "off" => LogLevel.Off,
    "verbose" => LogLevel.Verbose,
    _ => LogLevel.Messages
};
var logger = new LspLogger(Console.Error) { Level = logLevel };

var server = new LspServer(stdin, stdout, logger);
await server.RunAsync();
