"""Scripted LSP session against an installed planter-language-server (task 10.1).

Usage: python3 -I lsp_session.py <server-binary> <document-path>
Prints every response; exits non-zero on the first failed assertion.
"""
import json
import pathlib
import subprocess
import sys

binary, doc_path = sys.argv[1], pathlib.Path(sys.argv[2]).resolve()
text = doc_path.read_text()
uri = doc_path.as_uri()
proc = subprocess.Popen([binary], stdin=subprocess.PIPE, stdout=subprocess.PIPE)
next_id = 0


def send(message):
    body = json.dumps(message).encode()
    proc.stdin.write(b"Content-Length: %d\r\n\r\n" % len(body) + body)
    proc.stdin.flush()


def read():
    length = None
    while True:
        line = proc.stdout.readline()
        if line in (b"\r\n", b""):
            break
        name, _, value = line.decode().partition(":")
        if name.lower() == "content-length":
            length = int(value)
    assert length is not None, "server closed the stream"
    return json.loads(proc.stdout.read(length))


def request(method, params):
    global next_id
    next_id += 1
    send({"jsonrpc": "2.0", "id": next_id, "method": method, "params": params})
    while True:
        message = read()
        if message.get("id") == next_id:
            assert "error" not in message, message
            print(f"<- {method}: {json.dumps(message['result'])[:400]}")
            return message["result"]


def notify(method, params):
    send({"jsonrpc": "2.0", "method": method, "params": params})


def line_col(needle, nth=0, offset=0):
    """LSP position of the nth occurrence of needle (ASCII document, so UTF-16 == bytes)."""
    start = -1
    for _ in range(nth + 1):
        start = text.index(needle, start + 1)
    start += offset
    line = text.count("\n", 0, start)
    return {"line": line, "character": start - (text.rfind("\n", 0, start) + 1)}


init = request("initialize", {"processId": None, "rootUri": None, "capabilities": {
    "general": {"positionEncodings": ["utf-16"]}}})
caps = init["capabilities"]
assert init["serverInfo"]["name"] == "planter-language-server", init
assert caps.get("positionEncoding") == "utf-16", caps
for key in ("documentSymbolProvider", "definitionProvider", "referencesProvider",
            "hoverProvider", "completionProvider", "documentFormattingProvider"):
    assert caps.get(key), key
notify("initialized", {})

notify("textDocument/didOpen", {"textDocument": {
    "uri": uri, "languageId": "plant", "version": 1, "text": text}})
while True:
    message = read()
    if message.get("method") == "textDocument/publishDiagnostics":
        break
diagnostics = message["params"]["diagnostics"]
print(f"<- diagnostics: {json.dumps(diagnostics)[:600]}")
codes = sorted({d.get("code") for d in diagnostics})
# `adds mature` (arity 0) beside mature/1 everywhere else.
assert "PLANT004" in codes, codes
assert all(d["severity"] != 1 for d in diagnostics), "the document loads; no errors expected"

doc = {"textDocument": {"uri": uri}}
symbols = request("textDocument/documentSymbol", doc)
names = [s["name"] for s in symbols]
for expected in ("GetAxe", "ChopLog", "Plant"):
    assert expected in names, names

use = line_col("hasAxe", nth=1)  # the read in ChopLog's needs
definition = request("textDocument/definition", {**doc, "position": use})
targets = definition if isinstance(definition, list) else [definition]
assert any(t["range"]["start"] == line_col("hasAxe", nth=0) for t in targets), targets

references = request("textDocument/references", {**doc, "position": use,
                                                  "context": {"includeDeclaration": True}})
assert len(references) == 2, references

hover = request("textDocument/hover", {**doc, "position": line_col("ChopLog", offset=2)})
value = hover["contents"]["value"] if isinstance(hover["contents"], dict) else str(hover["contents"])
assert "ChopLog" in value and "4" in value, value

completion = request("textDocument/completion", {**doc, "position": line_col("    needs axeAvailable", offset=10)})
items = completion["items"] if isinstance(completion, dict) else completion
labels = {i["label"] for i in items}
assert any(label.startswith("axeAvailable") for label in labels), labels

edits = request("textDocument/formatting", {**doc, "options": {"tabSize": 4, "insertSpaces": True}})
assert edits == [] or (len(edits) == 1 and "operator ChopLog" in edits[0]["newText"]), edits

request("shutdown", None)
notify("exit", None)
assert proc.wait(timeout=10) == 0, proc.returncode
print("session passed")
