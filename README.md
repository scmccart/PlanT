# PlanT

A hybrid planning algorithm library that combines GraphPlan's planning graph approach with STRIPS' action representation, providing efficient automated planning capabilities across multiple programming languages.

## Overview

PlanT enables developers to embed sophisticated planning logic into applications across game engines, AI systems, and autonomous agents. The library uses Prolog-style facts for world state modeling and follows the STRIPS action format with preconditions, add effects, and remove effects.

### Key Features

- **Hybrid Algorithm**: Combines GraphPlan's graph expansion with STRIPS action format
- **Cross-Language Support**: Consistent functionality across .NET, TypeScript, and Rust
- **Immutable State Management**: Thread-safe, immutable state transitions
- **Pluggable Storage**: Multi-layered storage architecture for persistence
- **Performance Controls**: Per-session timeout and iteration controls

## Getting Started

### .NET

```csharp
// Example usage coming soon
```

### Building

```bash
# Build the solution
dotnet build dotnet/PlanT.sln

# Run tests
dotnet test dotnet/PlanT.sln
```

## Project Structure

- `dotnet/` - C# implementation
- `typescript/` - TypeScript implementation (planned)
- `rust/` - Rust implementation (planned)
- `docs/` - Design documentation and requirements

## Documentation

- [Design Document](docs/design.md) - Detailed architecture and design decisions
- [Requirements](docs/requirements.md) - Product requirements and goals

## License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.

## Contributing

Contributions are welcome! Please read the design document to understand the project architecture before contributing.
