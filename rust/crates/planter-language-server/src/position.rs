//! Converting between the language's code-point positions and the protocol's encoding.
//!
//! Everything inside the server is in the language's own positions: 1-based lines and columns,
//! columns counted in Unicode code points, a line ended only by a line feed (so a carriage return
//! is an ordinary character), and a single leading U+FEFF occupying no column
//! (`docs/designs/language.md`, "Characters and positions"). The protocol counts 0-based lines
//! and columns in the negotiated encoding's code units, over the text exactly as the client
//! sent it. [`LineIndex`] converts at that boundary only, one line at a time.

use planter_language::Position;

/// The position encoding negotiated with the client.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Encoding {
    /// UTF-16 code units: the protocol's mandatory default.
    Utf16,
    /// UTF-32 code units, which are code points.
    Utf32,
}

impl Encoding {
    fn units(self, character: char) -> u32 {
        match self {
            Self::Utf16 => u32::try_from(character.len_utf16()).unwrap_or(1),
            Self::Utf32 => 1,
        }
    }
}

/// A protocol position: a 0-based line and a 0-based column in the negotiated encoding.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct ProtocolPosition {
    /// The 0-based line.
    pub line: u32,
    /// The 0-based column, in code units of the negotiated [`Encoding`].
    pub character: u32,
}

/// The lines of one text, for converting positions in either direction.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct LineIndex {
    text: String,
    /// The byte offset at which each line starts. Never empty.
    line_starts: Vec<usize>,
}

const BYTE_ORDER_MARK: char = '\u{FEFF}';

impl LineIndex {
    /// Indexes `text`'s lines. Only a line feed ends a line.
    #[must_use]
    pub fn new(text: &str) -> Self {
        let mut line_starts = vec![0];
        line_starts.extend(
            text.char_indices()
                .filter(|&(_, character)| character == '\n')
                .map(|(offset, _)| offset + 1),
        );
        Self {
            text: text.to_owned(),
            line_starts,
        }
    }

    /// The text of 0-based `line`, without its line feed; a carriage return stays in it.
    fn line(&self, line: usize) -> &str {
        let start = self.line_starts[line];
        let end = self
            .line_starts
            .get(line + 1)
            .map_or(self.text.len(), |next| next - 1);
        &self.text[start..end]
    }

    fn last_line(&self) -> usize {
        self.line_starts.len() - 1
    }

    /// The line's code points that occupy columns, and the units of any leading byte order mark
    /// (which occupies no column but is part of the client's text).
    fn columns(&self, line: usize) -> (&str, u32) {
        let text = self.line(line);
        match text.strip_prefix(BYTE_ORDER_MARK) {
            Some(rest) if line == 0 => (rest, 1),
            _ => (text, 0),
        }
    }

    /// Converts a language position to the protocol's, clamping a line past the last to the end
    /// of the text and a column past the end of its line to that line's end.
    #[must_use]
    pub fn to_protocol(&self, position: Position, encoding: Encoding) -> ProtocolPosition {
        let requested = position.line().saturating_sub(1);
        let (line, column) = if requested > self.last_line() {
            (self.last_line(), usize::MAX)
        } else {
            (requested, position.column().saturating_sub(1))
        };
        let (text, offset) = self.columns(line);
        let character = offset
            + text
                .chars()
                .take(column)
                .map(|character| encoding.units(character))
                .sum::<u32>();
        ProtocolPosition {
            line: u32::try_from(line).unwrap_or(u32::MAX),
            character,
        }
    }

    /// Converts a protocol position to the language's, clamping a line past the last to the end
    /// of the text and a column past the end of its line to that line's end. A column inside a
    /// character (between the two halves of a UTF-16 surrogate pair) rounds down to it.
    #[must_use]
    pub fn to_language(&self, position: ProtocolPosition, encoding: Encoding) -> Position {
        let requested = usize::try_from(position.line).unwrap_or(usize::MAX);
        let (line, character) = if requested > self.last_line() {
            (self.last_line(), u32::MAX)
        } else {
            (requested, position.character)
        };
        let (text, offset) = self.columns(line);
        let mut remaining = character.saturating_sub(offset);
        let mut column = 1;
        for code_point in text.chars() {
            let units = encoding.units(code_point);
            if remaining < units {
                break;
            }
            remaining -= units;
            column += 1;
        }
        Position::new(line + 1, column)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn protocol(line: u32, character: u32) -> ProtocolPosition {
        ProtocolPosition { line, character }
    }

    #[test]
    fn ascii_columns_are_shifted_to_zero_based() {
        let index = LineIndex::new("ab\ncd\n");
        assert_eq!(
            index.to_protocol(Position::new(2, 2), Encoding::Utf16),
            protocol(1, 1)
        );
        assert_eq!(
            index.to_language(protocol(1, 1), Encoding::Utf32),
            Position::new(2, 2)
        );
    }

    #[test]
    fn an_astral_character_is_two_utf16_units_and_one_utf32_unit() {
        let index = LineIndex::new("p(\"🌲\" x).");
        // `x` is code-point column 7.
        let x = Position::new(1, 7);
        assert_eq!(index.to_protocol(x, Encoding::Utf16), protocol(0, 7));
        assert_eq!(index.to_protocol(x, Encoding::Utf32), protocol(0, 6));
        assert_eq!(index.to_language(protocol(0, 7), Encoding::Utf16), x);
        assert_eq!(index.to_language(protocol(0, 6), Encoding::Utf32), x);
    }

    #[test]
    fn a_column_inside_a_surrogate_pair_rounds_down() {
        let index = LineIndex::new("\"🌲\"");
        // UTF-16 column 2 is the low surrogate of the tree, at code-point column 2.
        assert_eq!(
            index.to_language(protocol(0, 2), Encoding::Utf16),
            Position::new(1, 2)
        );
    }

    #[test]
    fn a_carriage_return_is_an_ordinary_character() {
        let index = LineIndex::new("ab\r\ncd\r\n");
        // Column 3 of line 1 is the carriage return, column 4 just after it.
        assert_eq!(
            index.to_protocol(Position::new(1, 4), Encoding::Utf16),
            protocol(0, 3)
        );
        assert_eq!(
            index.to_language(protocol(0, 3), Encoding::Utf16),
            Position::new(1, 4)
        );
        assert_eq!(
            index.to_protocol(Position::new(2, 1), Encoding::Utf32),
            protocol(1, 0)
        );
    }

    #[test]
    fn an_empty_last_line_is_a_line() {
        let index = LineIndex::new("ab\n");
        assert_eq!(
            index.to_protocol(Position::new(2, 1), Encoding::Utf16),
            protocol(1, 0)
        );
        assert_eq!(
            index.to_language(protocol(1, 0), Encoding::Utf16),
            Position::new(2, 1)
        );
        let empty = LineIndex::new("");
        assert_eq!(
            empty.to_protocol(Position::START, Encoding::Utf16),
            protocol(0, 0)
        );
    }

    #[test]
    fn positions_past_the_end_of_a_line_clamp() {
        let index = LineIndex::new("ab\ncd");
        assert_eq!(
            index.to_protocol(Position::new(1, 40), Encoding::Utf16),
            protocol(0, 2)
        );
        assert_eq!(
            index.to_language(protocol(0, 40), Encoding::Utf16),
            Position::new(1, 3)
        );
        // Past the last line: the end of the text.
        assert_eq!(
            index.to_protocol(Position::new(9, 1), Encoding::Utf16),
            protocol(1, 2)
        );
        assert_eq!(
            index.to_language(protocol(9, 0), Encoding::Utf16),
            Position::new(2, 3)
        );
    }

    #[test]
    fn a_leading_byte_order_mark_is_in_the_text_but_not_a_column() {
        let index = LineIndex::new("\u{FEFF}ab\ncd");
        assert_eq!(
            index.to_protocol(Position::new(1, 1), Encoding::Utf16),
            protocol(0, 1)
        );
        assert_eq!(
            index.to_language(protocol(0, 2), Encoding::Utf32),
            Position::new(1, 2)
        );
        // Only on the first line, and only at its start.
        assert_eq!(
            index.to_protocol(Position::new(2, 2), Encoding::Utf16),
            protocol(1, 1)
        );
    }
}
