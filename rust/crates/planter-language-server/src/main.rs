//! The `planter-language-server` executable: the `Planter` language server over standard input and
//! output, or its version with `--version`.

use std::process::ExitCode;

use lsp_server::Connection;
use planter_language_server::server::{self, NAME, VERSION};

fn main() -> ExitCode {
    let mut arguments = std::env::args().skip(1);
    match arguments.next().as_deref() {
        None => {}
        Some("--version" | "-V") => {
            println!("{NAME} {VERSION}");
            return ExitCode::SUCCESS;
        }
        Some("--help" | "-h") => {
            println!(
                "{NAME} {VERSION}\n\nThe Planter language server. Start it from an editor's \
                 language client; it speaks the Language Server Protocol over standard input \
                 and output.\n\nOptions:\n  --version  Print the version and exit\n  --help     \
                 Print this help and exit"
            );
            return ExitCode::SUCCESS;
        }
        Some(other) => {
            eprintln!("{NAME}: unknown argument `{other}` (try --help)");
            return ExitCode::from(2);
        }
    }

    let (connection, io_threads) = Connection::stdio();
    let exit = server::run(&connection);
    drop(connection);
    let joined = io_threads.join();
    match exit {
        Ok(exit) => {
            if let Err(error) = joined {
                eprintln!("{NAME}: {error}");
            }
            ExitCode::from(exit.code())
        }
        Err(error) => {
            eprintln!("{NAME}: {error}");
            ExitCode::FAILURE
        }
    }
}
