# Valid example

An unmarked block that loads.

```plant
mature(oak).
operator Chop(?t) cost 2
    needs mature(?t)
    adds log(?t)
    drops mature(?t).
?- log(oak).
```
