import Foundation

/// Headless command-line helpers for testing without UI / permissions:
///   Kadraj --make-sample <outFolder>                 synthetic recording project (screen.mov, camera.mov, events.json, project.json)
///   Kadraj --frame <projectFolder> <outputSeconds> <out.png>   render one composed frame at 1920 long side
///   Kadraj --render <projectFolder> <out.mp4>         export the whole project (1080p, 30 fps) with AVAssetExportSession
/// OWNER: rendering agent.
enum DevTools {
    /// Returns true if a dev command was handled (app should exit).
    static func handleCommandLine() -> Bool {
        let args = CommandLine.arguments
        guard args.count >= 2, args[1].hasPrefix("--") else { return false }
        fatalError("TODO")
    }
}
