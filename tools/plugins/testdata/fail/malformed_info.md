# Malformed info strings

```plant fails=nonGroundFact
mature(?x).
```

```plant fails=nonGroundFact@0:8
mature(?x).
```

```plant fails=notAKind@1:8
mature(?x).
```

```plant loads
mature(oak).
```

```plant fails=nonGroundFact@1:8 strict
mature(?x).
```
