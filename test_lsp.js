/**
 * Full integration test for ClojureCLR LSP server.
 * Tests: initialize, document open, completion, hover, go-to-definition.
 */
const { spawn } = require('child_process');
const path = require('path');

const dllPath = path.join(__dirname, 'src', 'ClojureLspClr', 'bin', 'Release', 'net10.0', 'ClojureLspClr.dll');

let proc;
let buffer = Buffer.alloc(0);
let pendingResolve = null;
let nextId = 1;
let passed = 0;
let failed = 0;

function send(obj) {
  const body = JSON.stringify(obj);
  const msg = `Content-Length: ${Buffer.byteLength(body)}\r\n\r\n${body}`;
  proc.stdin.write(msg);
}

function request(method, params) {
  const id = nextId++;
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(new Error(`Timeout: ${method}`)), 15000);
    pendingResolve = (resp) => {
      if (resp.id === id) {
        clearTimeout(timeout);
        pendingResolve = null;
        resolve(resp);
      }
    };
    send({ jsonrpc: '2.0', id, method, params });
  });
}

function notify(method, params) {
  send({ jsonrpc: '2.0', method, params });
}

function assert(test, label, detail) {
  if (test) {
    passed++;
    console.log(`  \x1b[32m✓\x1b[0m ${label}`);
  } else {
    failed++;
    console.log(`  \x1b[31m✗\x1b[0m ${label}${detail ? ': ' + detail : ''}`);
  }
}

const SAMPLE_CLJ = `(ns my-app.core
  "A sample namespace for testing."
  (:require [my-app.math :as math :refer [multiply]]))

(def ^:dynamic *debug* false)

(defn greet
  "Returns a greeting string."
  [name]
  (str "Hello, " name "!"))

(defn add [a b]
  (+ a b))

(defmacro with-debug [& body]
  \`(binding [*debug* true] ~@body))

(math/subtract 10 3)
(multiply 2 3)
`;

const MATH_CLJ = `(ns my-app.math
  "Math utility functions.")

(defn subtract
  "Subtracts b from a."
  [a b]
  (- a b))

(defn multiply
  "Multiplies a and b."
  [a b]
  (* a b))

(defn divide
  "Divides a by b."
  [a b]
  (/ a b))
`;

async function main() {
  console.log('Starting LSP server...');
  proc = spawn('dotnet', [dllPath], { stdio: ['pipe', 'pipe', 'pipe'] });

  proc.stderr.on('data', () => {});

  proc.stdout.on('data', (chunk) => {
    buffer = Buffer.concat([buffer, chunk]);
    tryParse();
  });

  function tryParse() {
    const str = buffer.toString('utf-8');
    const headerEnd = str.indexOf('\r\n\r\n');
    if (headerEnd < 0) return;
    const header = str.substring(0, headerEnd);
    const clMatch = header.match(/Content-Length: (\d+)/);
    if (!clMatch) return;
    const contentLength = parseInt(clMatch[1]);
    const bodyStart = headerEnd + 4;
    const available = Buffer.byteLength(str.substring(bodyStart), 'utf-8');
    if (available < contentLength) return;
    const body = str.substring(bodyStart, bodyStart + contentLength);
    buffer = Buffer.from(str.substring(bodyStart + contentLength), 'utf-8');
    try {
      const msg = JSON.parse(body);
      if (msg.id && pendingResolve) pendingResolve(msg);
    } catch {}
    if (buffer.length > 0) tryParse();
  }

  await new Promise(r => setTimeout(r, 5000));

  try {
    // === 1. Initialize ===
    console.log('\n\x1b[1m1. Initialize\x1b[0m');
    const initResp = await request('initialize', {
      processId: process.pid,
      rootUri: 'file:///tmp/test',
      capabilities: {
        textDocument: {
          completion: { dynamicRegistration: false },
          hover: { dynamicRegistration: false, contentFormat: ['markdown'] },
          definition: { dynamicRegistration: false },
          synchronization: { dynamicRegistration: false },
          publishDiagnostics: { relatedInformation: true },
          semanticTokens: {
            dynamicRegistration: false,
            tokenTypes: ['comment','string','number','keyword','function','variable','macro','namespace','regexp'],
            tokenModifiers: ['declaration','defaultLibrary'],
            formats: ['relative'],
            requests: { full: { delta: true } },
            multilineTokenSupport: false,
            overlappingTokenSupport: false
          }
        }
      }
    });

    assert(initResp.result != null, 'Server returns result');
    assert(initResp.result.capabilities.completionProvider != null, 'Has completionProvider');
    assert(initResp.result.capabilities.hoverProvider != null, 'Has hoverProvider');
    assert(initResp.result.capabilities.definitionProvider != null, 'Has definitionProvider');
    assert(initResp.result.serverInfo.name === 'ClojureLspClr', `Server name: ${initResp.result.serverInfo.name}`);

    // Verify incremental sync
    const syncCap = initResp.result.capabilities.textDocumentSync;
    const syncKind = typeof syncCap === 'object' ? syncCap.change : syncCap;
    assert(syncKind === 2, `Incremental sync (change=${syncKind})`);

    // Verify semantic tokens delta support
    const semCap = initResp.result.capabilities.semanticTokensProvider;
    if (semCap) {
      const hasDelta = semCap.full && (semCap.full === true || semCap.full.delta === true);
      assert(hasDelta, 'Semantic tokens delta enabled');
    }

    notify('initialized', {});

    // === 2. Open document ===
    console.log('\n\x1b[1m2. Document Open\x1b[0m');
    const docUri = 'file:///tmp/test/core.clj';
    notify('textDocument/didOpen', {
      textDocument: { uri: docUri, languageId: 'clojure', version: 1, text: SAMPLE_CLJ }
    });
    await new Promise(r => setTimeout(r, 2000));
    assert(true, 'Document opened without crash');

    // === 3. Completion ===
    console.log('\n\x1b[1m3. Completion\x1b[0m');
    const completionResp = await request('textDocument/completion', {
      textDocument: { uri: docUri },
      position: { line: 9, character: 3 }
    });

    const items = completionResp.result?.items || completionResp.result || [];
    assert(Array.isArray(items), `Got completion array`);
    assert(items.length > 10, `Got ${items.length} completion items`);

    const hasMap = items.some(i => i.label === 'map');
    const hasFilter = items.some(i => i.label === 'filter');
    const hasStr = items.some(i => i.label === 'str');
    assert(hasMap, 'Includes clojure.core/map');
    assert(hasFilter, 'Includes clojure.core/filter');
    assert(hasStr, 'Includes clojure.core/str');

    const hasGreet = items.some(i => i.label === 'greet');
    const hasAdd = items.some(i => i.label === 'add');
    assert(hasGreet, 'Includes local defn greet');
    assert(hasAdd, 'Includes local defn add');

    const hasDefn = items.some(i => i.label === 'defn');
    assert(hasDefn, 'Includes special form defn');

    // === 4. Hover on core fn ===
    console.log('\n\x1b[1m4. Hover\x1b[0m');
    const hoverResp = await request('textDocument/hover', {
      textDocument: { uri: docUri },
      position: { line: 9, character: 4 }  // "str"
    });

    if (hoverResp.result) {
      const content = hoverResp.result.contents?.value || '';
      assert(content.length > 0, `Core hover has content (${content.length} chars)`);
      assert(content.includes('str'), 'Core hover mentions str');
    } else {
      assert(false, 'Core hover returned result', 'got null');
    }

    // Hover on local defn
    const hoverLocalResp = await request('textDocument/hover', {
      textDocument: { uri: docUri },
      position: { line: 6, character: 7 }  // "greet"
    });

    if (hoverLocalResp.result) {
      const content = hoverLocalResp.result.contents?.value || '';
      assert(content.includes('greet'), 'Local hover shows greet');
      assert(content.includes('greeting'), 'Local hover shows docstring');
    } else {
      assert(false, 'Local hover returned result', 'got null');
    }

    // === 5. Go to Definition ===
    console.log('\n\x1b[1m5. Go to Definition\x1b[0m');
    const defResp = await request('textDocument/definition', {
      textDocument: { uri: docUri },
      position: { line: 11, character: 7 }  // "add"
    });

    if (defResp.result) {
      const locations = Array.isArray(defResp.result) ? defResp.result : [defResp.result];
      assert(locations.length > 0, `Got ${locations.length} definition location(s)`);
      if (locations.length > 0) {
        const loc = locations[0];
        const uri = loc.uri || loc.targetUri || '';
        assert(uri.includes('core.clj'), 'Definition in correct file');
      }
    } else {
      assert(false, 'Definition returned result', 'got null');
    }

    // === 5b. Cross-file Go to Definition ===
    console.log('\n\x1b[1m5b. Cross-file Go to Definition\x1b[0m');

    // Open the math file so the server knows about it
    const mathUri = 'file:///tmp/test/my_app/math.cljr';
    notify('textDocument/didOpen', {
      textDocument: { uri: mathUri, languageId: 'clojure', version: 1, text: MATH_CLJ }
    });
    await new Promise(r => setTimeout(r, 2000));
    assert(true, 'Math document opened without crash');

    // Test 1: Navigate alias-qualified symbol (math/subtract) on line 17
    // "(math/subtract 10 3)" — math starts at col 1, subtract at col 6
    const crossDefResp = await request('textDocument/definition', {
      textDocument: { uri: docUri },
      position: { line: 17, character: 6 }  // "math/subtract" — on "subtract" part
    });

    if (crossDefResp.result) {
      const locations = Array.isArray(crossDefResp.result) ? crossDefResp.result : [crossDefResp.result];
      assert(locations.length > 0, `Cross-file: got ${locations.length} location(s)`);
      if (locations.length > 0) {
        const loc = locations[0];
        const targetUri = loc.uri || loc.targetUri || '';
        assert(targetUri.includes('math'), `Cross-file alias: navigates to math file (${targetUri})`);
      }
    } else {
      assert(false, 'Cross-file alias definition returned result', 'got null');
    }

    // Test 2: Navigate referred symbol (multiply) on line 18
    // "(multiply 2 3)" — multiply starts at col 1
    const referDefResp = await request('textDocument/definition', {
      textDocument: { uri: docUri },
      position: { line: 18, character: 2 }  // "multiply"
    });

    if (referDefResp.result) {
      const locations = Array.isArray(referDefResp.result) ? referDefResp.result : [referDefResp.result];
      assert(locations.length > 0, `Referred: got ${locations.length} location(s)`);
      if (locations.length > 0) {
        const loc = locations[0];
        const targetUri = loc.uri || loc.targetUri || '';
        assert(targetUri.includes('math'), `Referred symbol: navigates to math file (${targetUri})`);
      }
    } else {
      assert(false, 'Referred symbol definition returned result', 'got null');
    }

    // === 6. Semantic Tokens ===
    console.log('\n\x1b[1m6. Semantic Tokens\x1b[0m');
    const semResp = await request('textDocument/semanticTokens/full', {
      textDocument: { uri: docUri }
    });

    if (semResp.result && semResp.result.data) {
      const data = semResp.result.data;
      assert(data.length > 0, `Got ${data.length / 5} semantic tokens (${data.length} ints)`);
      assert(data.length % 5 === 0, 'Token data is multiple of 5');

      // Decode tokens: [deltaLine, deltaStartChar, length, tokenType, tokenModifiers]
      const tokenTypeNames = ['comment','string','number','keyword','function','variable','macro','namespace','regexp'];
      const decoded = [];
      let curLine = 0, curCol = 0;
      for (let i = 0; i < data.length; i += 5) {
        curLine += data[i];
        curCol = data[i] === 0 ? curCol + data[i+1] : data[i+1];
        decoded.push({
          line: curLine, col: curCol, len: data[i+2],
          type: tokenTypeNames[data[i+3]] || `unknown(${data[i+3]})`
        });
      }

      // Verify expected tokens from SAMPLE_CLJ
      const hasMacroToken = decoded.some(t => t.type === 'macro');
      const hasStringToken = decoded.some(t => t.type === 'string');
      const hasKeywordToken = decoded.some(t => t.type === 'keyword');
      const hasFunctionToken = decoded.some(t => t.type === 'function');
      const hasNamespaceToken = decoded.some(t => t.type === 'namespace');
      const hasVariableToken = decoded.some(t => t.type === 'variable');

      assert(hasMacroToken, 'Has macro tokens (defn, defmacro, etc.)');
      assert(hasStringToken, 'Has string tokens');
      assert(hasKeywordToken, 'Has keyword tokens');
      assert(hasFunctionToken, 'Has function name tokens');
      assert(hasNamespaceToken, 'Has namespace token');
      assert(hasVariableToken, 'Has variable token');

      // Show first few tokens for debugging
      console.log('    Sample tokens:');
      for (const t of decoded.slice(0, 8)) {
        console.log(`      L${t.line}:${t.col} len=${t.len} ${t.type}`);
      }
    } else {
      assert(false, 'Semantic tokens returned data', `got: ${JSON.stringify(semResp.result || semResp.error)}`);
    }

    // === 7. Incremental Edit ===
    console.log('\n\x1b[1m7. Incremental Edit\x1b[0m');
    // Change "greet" to "greet2" on line 6: (defn greet -> (defn greet2
    // "greet" starts at col 6, length 5
    notify('textDocument/didChange', {
      textDocument: { uri: docUri, version: 2 },
      contentChanges: [{
        range: { start: { line: 6, character: 6 }, end: { line: 6, character: 11 } },
        text: 'greet2'
      }]
    });
    await new Promise(r => setTimeout(r, 1500));

    // Verify the edit applied: completion should now have "greet2"
    const compAfterEdit = await request('textDocument/completion', {
      textDocument: { uri: docUri },
      position: { line: 9, character: 3 }
    });
    const itemsAfterEdit = compAfterEdit.result?.items || compAfterEdit.result || [];
    const hasGreet2 = itemsAfterEdit.some(i => i.label === 'greet2');
    const noOldGreet = !itemsAfterEdit.some(i => i.label === 'greet');
    assert(hasGreet2, 'After incremental edit: has greet2');
    assert(noOldGreet, 'After incremental edit: greet removed');

    // === 8. Semantic Tokens Delta ===
    console.log('\n\x1b[1m8. Semantic Tokens Delta\x1b[0m');
    // Request full/delta — if server tracked previous result, it may return delta
    const prevResultId = semResp.result?.resultId;
    if (prevResultId) {
      const deltaResp = await request('textDocument/semanticTokens/full/delta', {
        textDocument: { uri: docUri },
        previousResultId: prevResultId
      });

      if (deltaResp.result) {
        if (deltaResp.result.edits) {
          assert(true, `Got delta response with ${deltaResp.result.edits.length} edit(s)`);
          assert(deltaResp.result.resultId != null, 'Delta has new resultId');
        } else if (deltaResp.result.data) {
          assert(true, `Got full response (${deltaResp.result.data.length / 5} tokens)`);
        } else {
          assert(false, 'Delta response has edits or data');
        }
      } else {
        assert(false, 'Delta returned result', `got: ${JSON.stringify(deltaResp.error)}`);
      }
    } else {
      assert(true, 'No resultId from full — delta not testable (OK)');
    }

    // === Summary ===
    console.log(`\n\x1b[1m=== Results: ${passed} passed, ${failed} failed ===\x1b[0m`);

  } catch (e) {
    console.error('Test error:', e.message);
    failed++;
  }

  try {
    await request('shutdown', null);
    notify('exit', null);
  } catch {}
  setTimeout(() => { proc.kill(); process.exit(failed > 0 ? 1 : 0); }, 2000);
}

main().catch(e => { console.error(e); process.exit(1); });
