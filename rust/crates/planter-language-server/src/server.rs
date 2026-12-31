//! The imperative shell: the protocol loop, the open documents, and `.editorconfig` reading.
//!
//! [`run`] speaks the Language Server Protocol on any [`Connection`]: standard input and output
//! in the binary, an in-memory pair in the tests. It handles one message at a time on the
//! calling thread. Every answer comes from the pure [`crate::analysis`] of the document's latest
//! full text; this module only converts positions ([`crate::position`]), resolves configuration
//! ([`crate::config`]), and talks to the client.

use std::collections::HashMap;
use std::fmt;
use std::path::PathBuf;

use lsp_server::{Connection, ErrorCode, Message, Notification, ProtocolError, Request, Response};
use lsp_types::notification::{
    DidChangeTextDocument, DidChangeWatchedFiles, DidCloseTextDocument, DidOpenTextDocument,
    DidSaveTextDocument, Exit as ExitNotification, LogMessage, Notification as _,
    PublishDiagnostics,
};
use lsp_types::request::{
    Completion, DocumentSymbolRequest, Formatting, GotoDefinition, HoverRequest, References,
    RegisterCapability, Request as _, Shutdown,
};
use lsp_types::{
    ClientCapabilities, CompletionItem, CompletionItemKind, CompletionItemLabelDetails,
    CompletionOptions, CompletionParams, CompletionResponse, Diagnostic, DiagnosticSeverity,
    DidChangeTextDocumentParams, DidChangeWatchedFilesRegistrationOptions,
    DidCloseTextDocumentParams, DidOpenTextDocumentParams, DocumentFormattingParams,
    DocumentSymbol, DocumentSymbolParams, DocumentSymbolResponse, FileSystemWatcher, GlobPattern,
    GotoDefinitionParams, GotoDefinitionResponse, Hover, HoverContents, HoverParams,
    HoverProviderCapability, InitializeParams, InitializeResult, Location, LogMessageParams,
    MarkupContent, MarkupKind, MessageType, NumberOrString, OneOf, PositionEncodingKind,
    PublishDiagnosticsParams, ReferenceParams, Registration, RegistrationParams,
    ServerCapabilities, ServerInfo, TextDocumentPositionParams, TextDocumentSyncCapability,
    TextDocumentSyncKind, TextDocumentSyncOptions, TextDocumentSyncSaveOptions, TextEdit, Uri,
};
use serde_json::Value;

use crate::analysis::{self, Analysis, CompletionKind, SymbolKind, TextRange};
use crate::config::{LintConfig, Severity};
use crate::format;
use crate::position::{Encoding, LineIndex, ProtocolPosition};

/// The server's name, reported in `serverInfo` and by `--version`.
pub const NAME: &str = "planter-language-server";

/// The server's version: the Rust workspace version it was built from.
pub const VERSION: &str = env!("CARGO_PKG_VERSION");

/// The glob the server asks a client to watch.
const EDITORCONFIG_GLOB: &str = "**/.editorconfig";

/// How the protocol session ended.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Exit {
    /// `exit` after `shutdown`: the process exits with status 0.
    Clean,
    /// `exit` without `shutdown`, or the client went away: status 1.
    WithoutShutdown,
}

impl Exit {
    /// The process exit status the protocol prescribes.
    #[must_use]
    pub const fn code(self) -> u8 {
        match self {
            Self::Clean => 0,
            Self::WithoutShutdown => 1,
        }
    }
}

/// A failure of the protocol itself: the client broke the initialize handshake.
#[derive(Debug)]
pub struct ServerError(ProtocolError);

impl fmt::Display for ServerError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "protocol error: {}", self.0)
    }
}

impl std::error::Error for ServerError {}

impl From<ProtocolError> for ServerError {
    fn from(error: ProtocolError) -> Self {
        Self(error)
    }
}

/// Runs a whole session on `connection`: the `initialize` handshake, then every message until
/// `exit` or until the client disconnects.
///
/// # Errors
///
/// Returns [`ServerError`] when the client breaks the handshake (for example, by sending
/// something other than `initialize` first, other than a request the server refuses).
pub fn run(connection: &Connection) -> Result<Exit, ServerError> {
    let (id, params) = connection.initialize_start()?;
    let params: InitializeParams = serde_json::from_value(params).unwrap_or_default();
    let encoding = negotiate_encoding(&params.capabilities);
    let watching = supports_watcher_registration(&params.capabilities);
    let result = InitializeResult {
        capabilities: capabilities(encoding),
        server_info: Some(ServerInfo {
            name: NAME.to_owned(),
            version: Some(VERSION.to_owned()),
        }),
    };
    connection.initialize_finish(id, to_json(&result))?;

    let mut server = Server {
        connection,
        encoding,
        watching,
        documents: HashMap::new(),
        shutdown: false,
    };
    if watching {
        server.register_watcher();
    }
    Ok(server.serve())
}

/// UTF-32 when the client offers it, otherwise the mandatory UTF-16.
fn negotiate_encoding(capabilities: &ClientCapabilities) -> Encoding {
    let offers_utf32 = capabilities
        .general
        .as_ref()
        .and_then(|general| general.position_encodings.as_ref())
        .is_some_and(|encodings| encodings.contains(&PositionEncodingKind::UTF32));
    if offers_utf32 {
        Encoding::Utf32
    } else {
        Encoding::Utf16
    }
}

fn supports_watcher_registration(capabilities: &ClientCapabilities) -> bool {
    capabilities
        .workspace
        .as_ref()
        .and_then(|workspace| workspace.did_change_watched_files.as_ref())
        .and_then(|watched| watched.dynamic_registration)
        == Some(true)
}

fn capabilities(encoding: Encoding) -> ServerCapabilities {
    ServerCapabilities {
        position_encoding: Some(match encoding {
            Encoding::Utf16 => PositionEncodingKind::UTF16,
            Encoding::Utf32 => PositionEncodingKind::UTF32,
        }),
        text_document_sync: Some(TextDocumentSyncCapability::Options(
            TextDocumentSyncOptions {
                open_close: Some(true),
                change: Some(TextDocumentSyncKind::FULL),
                save: Some(TextDocumentSyncSaveOptions::Supported(true)),
                ..TextDocumentSyncOptions::default()
            },
        )),
        document_symbol_provider: Some(OneOf::Left(true)),
        definition_provider: Some(OneOf::Left(true)),
        references_provider: Some(OneOf::Left(true)),
        hover_provider: Some(HoverProviderCapability::Simple(true)),
        completion_provider: Some(CompletionOptions {
            trigger_characters: Some(vec!["?".to_owned()]),
            ..CompletionOptions::default()
        }),
        document_formatting_provider: Some(OneOf::Left(true)),
        ..ServerCapabilities::default()
    }
}

fn to_json(value: &impl serde::Serialize) -> Value {
    // Every value serialized here is an `lsp_types` structure, which always serializes.
    serde_json::to_value(value).unwrap_or(Value::Null)
}

/// One open document.
struct Document {
    version: Option<i32>,
    analysis: Analysis,
    lines: LineIndex,
    config: LintConfig,
}

struct Server<'a> {
    connection: &'a Connection,
    encoding: Encoding,
    watching: bool,
    documents: HashMap<Uri, Document>,
    shutdown: bool,
}

impl Server<'_> {
    fn serve(&mut self) -> Exit {
        while let Ok(message) = self.connection.receiver.recv() {
            match message {
                Message::Request(request) => self.request(request),
                Message::Notification(notification) => {
                    if notification.method == ExitNotification::METHOD {
                        return if self.shutdown {
                            Exit::Clean
                        } else {
                            Exit::WithoutShutdown
                        };
                    }
                    self.notification(notification);
                }
                // The only request the server sends is the watcher registration. If the client
                // rejects it, saves and opens become the refresh points again.
                Message::Response(response) => {
                    if response.response_result.is_err() {
                        self.watching = false;
                    }
                }
            }
        }
        Exit::WithoutShutdown
    }

    fn send(&self, message: impl Into<Message>) {
        // A closed channel means the client is gone; the loop ends on the next receive.
        let _ = self.connection.sender.send(message.into());
    }

    fn notify(&self, method: &str, params: &impl serde::Serialize) {
        self.send(Notification::new(method.to_owned(), to_json(params)));
    }

    fn log(&self, typ: MessageType, message: String) {
        self.notify(LogMessage::METHOD, &LogMessageParams { typ, message });
    }

    fn register_watcher(&self) {
        let options = DidChangeWatchedFilesRegistrationOptions {
            watchers: vec![FileSystemWatcher {
                glob_pattern: GlobPattern::String(EDITORCONFIG_GLOB.to_owned()),
                kind: None,
            }],
        };
        let params = RegistrationParams {
            registrations: vec![Registration {
                id: "planter-editorconfig-watcher".to_owned(),
                method: DidChangeWatchedFiles::METHOD.to_owned(),
                register_options: Some(to_json(&options)),
            }],
        };
        self.send(Request::new(
            "planter-register-watcher".to_owned().into(),
            RegisterCapability::METHOD.to_owned(),
            params,
        ));
    }

    // ----- requests -----

    fn request(&mut self, request: Request) {
        let id = request.id.clone();
        if self.shutdown {
            self.send(Response::new_err(
                id,
                ErrorCode::InvalidRequest as i32,
                "the server is shutting down".to_owned(),
            ));
            return;
        }
        let result = match request.method.as_str() {
            Shutdown::METHOD => {
                self.shutdown = true;
                Ok(Value::Null)
            }
            DocumentSymbolRequest::METHOD => {
                params::<DocumentSymbolParams>(request.params).map(|p| self.symbols(&p))
            }
            GotoDefinition::METHOD => {
                params::<GotoDefinitionParams>(request.params).map(|p| self.definition(&p))
            }
            References::METHOD => {
                params::<ReferenceParams>(request.params).map(|p| self.references(&p))
            }
            HoverRequest::METHOD => params::<HoverParams>(request.params).map(|p| self.hover(&p)),
            Completion::METHOD => {
                params::<CompletionParams>(request.params).map(|p| self.completion(&p))
            }
            Formatting::METHOD => {
                params::<DocumentFormattingParams>(request.params).map(|p| self.formatting(&p))
            }
            method => Err((
                ErrorCode::MethodNotFound,
                format!("unsupported request `{method}`"),
            )),
        };
        self.send(match result {
            Ok(value) => Response::new_ok(id, value),
            Err((code, message)) => Response::new_err(id, code as i32, message),
        });
    }

    fn lookup(
        &self,
        position: &TextDocumentPositionParams,
    ) -> Option<(&Document, planter_language::Position)> {
        let document = self.documents.get(&position.text_document.uri)?;
        let at = document.lines.to_language(
            ProtocolPosition {
                line: position.position.line,
                character: position.position.character,
            },
            self.encoding,
        );
        Some((document, at))
    }

    fn range(&self, document: &Document, range: TextRange) -> lsp_types::Range {
        let convert = |position| {
            let converted = document.lines.to_protocol(position, self.encoding);
            lsp_types::Position::new(converted.line, converted.character)
        };
        lsp_types::Range::new(convert(range.start), convert(range.end))
    }

    fn locations(&self, uri: &Uri, document: &Document, ranges: Vec<TextRange>) -> Vec<Location> {
        ranges
            .into_iter()
            .map(|range| Location::new(uri.clone(), self.range(document, range)))
            .collect()
    }

    fn symbols(&self, params: &DocumentSymbolParams) -> Value {
        let Some(document) = self.documents.get(&params.text_document.uri) else {
            return Value::Null;
        };
        let symbols: Vec<DocumentSymbol> = document
            .analysis
            .symbols()
            .into_iter()
            .map(|symbol| self.document_symbol(document, symbol))
            .collect();
        to_json(&DocumentSymbolResponse::Nested(symbols))
    }

    #[allow(deprecated)] // `DocumentSymbol::deprecated` must be written to build the struct.
    fn document_symbol(&self, document: &Document, symbol: analysis::Symbol) -> DocumentSymbol {
        let children: Vec<DocumentSymbol> = symbol
            .children
            .into_iter()
            .map(|child| self.document_symbol(document, child))
            .collect();
        DocumentSymbol {
            name: symbol.name,
            detail: symbol.detail,
            kind: match symbol.kind {
                SymbolKind::Fact => lsp_types::SymbolKind::CONSTANT,
                SymbolKind::Limit => lsp_types::SymbolKind::NUMBER,
                SymbolKind::Operator => lsp_types::SymbolKind::FUNCTION,
                SymbolKind::Section => lsp_types::SymbolKind::PROPERTY,
                SymbolKind::Goal => lsp_types::SymbolKind::EVENT,
            },
            tags: None,
            deprecated: None,
            range: self.range(document, symbol.range),
            selection_range: self.range(document, symbol.selection),
            children: (!children.is_empty()).then_some(children),
        }
    }

    fn definition(&self, params: &GotoDefinitionParams) -> Value {
        let position = &params.text_document_position_params;
        let Some((document, at)) = self.lookup(position) else {
            return Value::Null;
        };
        let ranges = document.analysis.definition(at);
        let locations = self.locations(&position.text_document.uri, document, ranges);
        to_json(&GotoDefinitionResponse::Array(locations))
    }

    fn references(&self, params: &ReferenceParams) -> Value {
        let position = &params.text_document_position;
        let Some((document, at)) = self.lookup(position) else {
            return Value::Null;
        };
        let ranges = document.analysis.references(at);
        to_json(&self.locations(&position.text_document.uri, document, ranges))
    }

    fn hover(&self, params: &HoverParams) -> Value {
        let Some((document, at)) = self.lookup(&params.text_document_position_params) else {
            return Value::Null;
        };
        let Some(hover) = document.analysis.hover(at) else {
            return Value::Null;
        };
        to_json(&Hover {
            contents: HoverContents::Markup(MarkupContent {
                kind: MarkupKind::Markdown,
                value: hover.markdown,
            }),
            range: Some(self.range(document, hover.range)),
        })
    }

    /// One edit replacing the whole document; no edits when it is already formatted; `null` when
    /// it has a syntax error, which the formatter refuses. The formatting options are ignored:
    /// the layout is canonical.
    fn formatting(&self, params: &DocumentFormattingParams) -> Value {
        let Some(document) = self.documents.get(&params.text_document.uri) else {
            return Value::Null;
        };
        let tree = document.analysis.tree();
        let Some(formatted) = format::format(tree) else {
            return Value::Null;
        };
        if formatted == tree.text() {
            return to_json(&Vec::<TextEdit>::new());
        }
        // The end-of-text token sits at the very end of the text.
        let end = tree
            .tokens()
            .last()
            .map_or(planter_language::Position::new(1, 1), |token| {
                token.span().end()
            });
        // The range starts at protocol position 0:0 rather than at the language's 1:1, which
        // sits after a leading byte order mark: the formatted text keeps the mark itself.
        let end = self.range(document, TextRange { start: end, end }).end;
        let range = lsp_types::Range::new(lsp_types::Position::new(0, 0), end);
        to_json(&vec![TextEdit::new(range, formatted)])
    }

    fn completion(&self, params: &CompletionParams) -> Value {
        let Some((document, at)) = self.lookup(&params.text_document_position) else {
            return Value::Null;
        };
        let items: Vec<CompletionItem> = document
            .analysis
            .completions(at)
            .into_iter()
            .map(|item| {
                let arity = item
                    .detail
                    .as_deref()
                    .filter(|_| item.kind == CompletionKind::Predicate)
                    .and_then(|detail| detail.rfind('/').map(|slash| detail[slash..].to_owned()));
                CompletionItem {
                    label: item.label,
                    label_details: arity.map(|arity| CompletionItemLabelDetails {
                        detail: Some(arity),
                        description: None,
                    }),
                    kind: Some(match item.kind {
                        CompletionKind::Keyword => CompletionItemKind::KEYWORD,
                        CompletionKind::Predicate => CompletionItemKind::FUNCTION,
                        CompletionKind::Variable => CompletionItemKind::VARIABLE,
                    }),
                    detail: item.detail,
                    ..CompletionItem::default()
                }
            })
            .collect();
        to_json(&CompletionResponse::Array(items))
    }

    // ----- notifications -----

    fn notification(&mut self, notification: Notification) {
        match notification.method.as_str() {
            DidOpenTextDocument::METHOD => {
                if let Ok(params) = params::<DidOpenTextDocumentParams>(notification.params) {
                    let document = params.text_document;
                    let config = self.resolve(&document.uri);
                    self.documents.insert(
                        document.uri.clone(),
                        Document {
                            version: Some(document.version),
                            analysis: Analysis::new(&document.text),
                            lines: LineIndex::new(&document.text),
                            config,
                        },
                    );
                    self.publish(&document.uri);
                }
            }
            DidChangeTextDocument::METHOD => {
                if let Ok(params) = params::<DidChangeTextDocumentParams>(notification.params) {
                    let uri = params.text_document.uri;
                    // Full sync: the last change holds the whole new text.
                    if let (Some(change), Some(document)) = (
                        params.content_changes.into_iter().last(),
                        self.documents.get_mut(&uri),
                    ) {
                        document.version = Some(params.text_document.version);
                        document.analysis = Analysis::new(&change.text);
                        document.lines = LineIndex::new(&change.text);
                        self.publish(&uri);
                    }
                }
            }
            DidSaveTextDocument::METHOD => {
                // Without a watcher, a save is when an edited `.editorconfig` is noticed.
                if !self.watching {
                    self.refresh_configuration();
                }
            }
            DidChangeWatchedFiles::METHOD => self.refresh_configuration(),
            DidCloseTextDocument::METHOD => {
                if let Ok(params) = params::<DidCloseTextDocumentParams>(notification.params) {
                    let uri = params.text_document.uri;
                    self.documents.remove(&uri);
                    self.notify(
                        PublishDiagnostics::METHOD,
                        &PublishDiagnosticsParams::new(uri, Vec::new(), None),
                    );
                }
            }
            _ => {}
        }
    }

    /// Re-resolves every open document's configuration and republishes its diagnostics.
    fn refresh_configuration(&mut self) {
        let uris: Vec<Uri> = self.documents.keys().cloned().collect();
        for uri in uris {
            let config = self.resolve(&uri);
            if let Some(document) = self.documents.get_mut(&uri) {
                document.config = config;
            }
            self.publish(&uri);
        }
    }

    /// The lint configuration for `uri`'s path, logging anything ignored. Only `file:` URIs
    /// resolve; every other scheme gets the defaults.
    fn resolve(&self, uri: &Uri) -> LintConfig {
        let Some(path) = file_path(uri.as_str()) else {
            return LintConfig::default();
        };
        let properties = match ec4rs::properties_of(&path) {
            Ok(properties) => properties,
            Err(error) => {
                self.log(
                    MessageType::WARNING,
                    format!(
                        "could not read .editorconfig for {}: {error}",
                        path.display()
                    ),
                );
                return LintConfig::default();
            }
        };
        let (config, problems) = LintConfig::from_properties(
            properties
                .iter()
                .map(|(key, value)| (key, value.into_str())),
        );
        for problem in problems {
            self.log(
                MessageType::WARNING,
                format!(".editorconfig for {}: {problem}", path.display()),
            );
        }
        config
    }

    fn publish(&self, uri: &Uri) {
        let Some(document) = self.documents.get(uri) else {
            return;
        };
        let diagnostics: Vec<Diagnostic> = document
            .analysis
            .diagnostics(&document.config)
            .into_iter()
            .map(|diagnostic| Diagnostic {
                range: self.range(document, diagnostic.range),
                severity: Some(match diagnostic.severity {
                    Severity::Error => DiagnosticSeverity::ERROR,
                    Severity::Warning => DiagnosticSeverity::WARNING,
                    Severity::Information => DiagnosticSeverity::INFORMATION,
                }),
                code: Some(NumberOrString::String(diagnostic.code.as_str().to_owned())),
                source: Some("plant".to_owned()),
                message: diagnostic.message,
                ..Diagnostic::default()
            })
            .collect();
        self.notify(
            PublishDiagnostics::METHOD,
            &PublishDiagnosticsParams::new(uri.clone(), diagnostics, document.version),
        );
    }
}

fn params<P: serde::de::DeserializeOwned>(value: Value) -> Result<P, (ErrorCode, String)> {
    serde_json::from_value(value).map_err(|error| (ErrorCode::InvalidParams, error.to_string()))
}

/// The local path a `file:` URI names, or `None` for any other URI (another scheme, a remote
/// host, or an undecodable path).
#[must_use]
pub fn file_path(uri: &str) -> Option<PathBuf> {
    let scheme_end = uri.find(':')?;
    if !uri[..scheme_end].eq_ignore_ascii_case("file") {
        return None;
    }
    let rest = uri[scheme_end + 1..].strip_prefix("//")?;
    let slash = rest.find('/')?;
    let (authority, path) = rest.split_at(slash);
    if !authority.is_empty() && !authority.eq_ignore_ascii_case("localhost") {
        return None;
    }
    let path = path.split(['?', '#']).next().unwrap_or(path);
    let decoded = percent_decode(path)?;
    // `file:///C:/dir` names `C:/dir` on Windows.
    let bytes = decoded.as_bytes();
    let drive = bytes.len() >= 3 && bytes[1].is_ascii_alphabetic() && bytes[2] == b':';
    if cfg!(windows) && drive {
        return Some(PathBuf::from(&decoded[1..]));
    }
    Some(PathBuf::from(decoded))
}

fn percent_decode(text: &str) -> Option<String> {
    let bytes = text.as_bytes();
    let mut decoded = Vec::with_capacity(bytes.len());
    let mut index = 0;
    while index < bytes.len() {
        if bytes[index] == b'%' {
            let hex = text.get(index + 1..index + 3)?;
            decoded.push(u8::from_str_radix(hex, 16).ok()?);
            index += 3;
        } else {
            decoded.push(bytes[index]);
            index += 1;
        }
    }
    String::from_utf8(decoded).ok()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn file_uris_name_local_paths() {
        assert_eq!(
            file_path("file:///home/a%20b/x.plant"),
            Some(PathBuf::from("/home/a b/x.plant"))
        );
        assert_eq!(
            file_path("file://localhost/tmp/x.plant"),
            Some(PathBuf::from("/tmp/x.plant"))
        );
    }

    #[test]
    fn other_uris_name_no_path() {
        assert_eq!(file_path("untitled:Untitled-1"), None);
        assert_eq!(file_path("file://server/share/x.plant"), None);
        assert_eq!(file_path("file:///bad%zz"), None);
        assert_eq!(file_path("https://example.com/x.plant"), None);
    }
}
