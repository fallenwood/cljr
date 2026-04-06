import * as path from 'path';
import * as fs from 'fs';
import { workspace, ExtensionContext, window } from 'vscode';
import {
    LanguageClient,
    LanguageClientOptions,
    ServerOptions,
    TransportKind,
} from 'vscode-languageclient/node';

let client: LanguageClient | undefined;

interface ServerCommand {
    command: string;
    args: string[];
}

export async function activate(context: ExtensionContext) {
    const serverCmd = resolveServerPath(context);

    if (!serverCmd) {
        window.showErrorMessage(
            'ClojureCLR LSP server not found. Set "clojureLspClr.serverPath" in settings, ' +
            'or ensure "ClojureLspClr" is on your PATH.'
        );
        return;
    }

    const serverOptions: ServerOptions = {
        run: {
            command: serverCmd.command,
            args: serverCmd.args,
            transport: TransportKind.stdio,
        },
        debug: {
            command: serverCmd.command,
            args: serverCmd.args,
            transport: TransportKind.stdio,
        },
    };

    const clientOptions: LanguageClientOptions = {
        documentSelector: [
            { scheme: 'file', language: 'clojure' },
            { scheme: 'untitled', language: 'clojure' },
        ],
        synchronize: {
            fileEvents: workspace.createFileSystemWatcher('**/*.{clj,cljs,cljc,edn}'),
        },
        initializationOptions: {},
    };

    client = new LanguageClient(
        'clojureLspClr',
        'Clojure (ClojureCLR LSP)',
        serverOptions,
        clientOptions
    );

    await client.start();
}

export async function deactivate(): Promise<void> {
    if (client) {
        await client.stop();
        client = undefined;
    }
}

function resolveServerPath(context: ExtensionContext): ServerCommand | undefined {
    // 1. Check user setting
    const configured = workspace.getConfiguration('clojureLspClr').get<string>('serverPath', '');
    if (configured) {
        if (configured.endsWith('.dll') && fs.existsSync(configured)) {
            return { command: 'dotnet', args: [configured] };
        }
        if (fs.existsSync(configured)) {
            return { command: configured, args: [] };
        }
    }

    // 2. Check bundled server (exe or dll next to extension)
    const exeName = process.platform === 'win32' ? 'ClojureLspClr.exe' : 'ClojureLspClr';
    const bundledExe = path.join(context.extensionPath, 'server', exeName);
    if (fs.existsSync(bundledExe)) {
        return { command: bundledExe, args: [] };
    }

    const bundledDll = path.join(context.extensionPath, 'server', 'ClojureLspClr.dll');
    if (fs.existsSync(bundledDll)) {
        return { command: 'dotnet', args: [bundledDll] };
    }

    // 3. Check development build location (relative to extension in repo)
    const devPaths = [
        path.join(context.extensionPath, '..', 'src', 'ClojureLspClr', 'bin', 'Release', 'net10.0', exeName),
        path.join(context.extensionPath, '..', 'src', 'ClojureLspClr', 'bin', 'Debug', 'net10.0', exeName),
    ];
    for (const p of devPaths) {
        if (fs.existsSync(p)) {
            return { command: p, args: [] };
        }
    }

    const devDll = path.join(context.extensionPath, '..', 'src', 'ClojureLspClr', 'bin', 'Release', 'net10.0', 'ClojureLspClr.dll');
    if (fs.existsSync(devDll)) {
        return { command: 'dotnet', args: [devDll] };
    }

    // 4. Search PATH
    const pathDirs = (process.env.PATH || '').split(path.delimiter);
    for (const dir of pathDirs) {
        const candidate = path.join(dir, exeName);
        if (fs.existsSync(candidate)) {
            return { command: candidate, args: [] };
        }
    }

    return undefined;
}
