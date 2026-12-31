# Editor setup for planter-language-server

Every client needs the same three things:

- **Command:** `planter-language-server`, with no arguments. It talks over stdin and stdout.
- **Files:** the `.plant` extension. Use `plant` as the language or file type id.
- **Root:** any folder. Each file is checked on its own, so the server needs no project root.

If the client can't find the command, use the full path the install script printed: by default `~/.local/bin/planter-language-server` on Linux, and `%LOCALAPPDATA%\Programs\planter-language-server\planter-language-server.exe` on Windows. A client started before the install, or before `PATH` changed, must be restarted to see it.

## VS Code

VS Code starts language servers only through an extension, and Planter does not ship one. Install a generic LSP client extension from the marketplace, and configure it to run the command `planter-language-server` for files matching `*.plant`. The setting names belong to the extension chosen, so read its documentation for them. Restart VS Code after installing the server so the extension sees the new `PATH`.

## Neovim

Neovim 0.11 and later configure a server with `vim.lsp.config`. In `init.lua`:

```lua
vim.filetype.add({ extension = { plant = 'plant' } })

vim.lsp.config('plant', {
  cmd = { 'planter-language-server' },
  filetypes = { 'plant' },
  root_markers = { '.editorconfig', '.git' },
})
vim.lsp.enable('plant')
```

Format with `:lua vim.lsp.buf.format()`. Check that the server attached with `:checkhealth vim.lsp`.

## Helix

In `~/.config/helix/languages.toml`:

```toml
[language-server.planter-language-server]
command = "planter-language-server"

[[language]]
name = "plant"
scope = "source.plant"
file-types = ["plant"]
roots = []
comment-token = "//"
indent = { tab-width = 4, unit = "    " }
language-servers = ["planter-language-server"]
```

Run `hx --health plant` to check that Helix finds the server. Format with `:format`.

## Other stdio LSP clients

Zed, Emacs (`eglot` or `lsp-mode`), Sublime Text (the LSP package), and any other client that runs a stdio language server take the same command and file extension in their own configuration format. Map the `.plant` extension to a language id such as `plant`, point the client at `planter-language-server` with no arguments, and use any folder as the root.

## Checking that it works

Open a `.plant` file with a deliberate mistake, for example a `needs` term nothing supplies. The client should show a `PLANT001` warning on it. If nothing appears:

- run `planter-language-server --version` in the shell the client starts from; it should print `planter-language-server 0.4.0`;
- check the client's language-server log, where the server also logs bad `.editorconfig` values;
- check that a `.editorconfig` doesn't set that lint's `severity = none`;
- fix any syntax error first: lints run only on files with no syntax error.

More depth: https://github.com/scmccart/Planter/blob/main/docs/guide/language-server.md
