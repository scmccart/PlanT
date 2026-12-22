# Fence forms

A tilde fence:

~~~plant
hasAxe.
~~~

A longer fence holding a shorter one, which does not close it:

````plant
// ```
axeAvailable.
operator GetAxe needs axeAvailable adds hasAxe.
?- hasAxe.
````

1. Inside a list item:

   ```plant
   tree(oak).
   ```

A semantic failure marked with the first error in the loader's order (line, column, kind name):

```plant fails=unbindableParameter@1:10
operator Op(?x) needs a adds b.
?- b.
```
