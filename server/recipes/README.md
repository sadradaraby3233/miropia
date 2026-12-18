# Recipe definitions

One JSON file per recipe:

```json
{ "recipe": "clay", "category": "Materials", "requires": { "mud": 1, "dirt": 1 }, "makes": 1 }
```

| Field | Meaning |
|---|---|
| `recipe` | Item ID the recipe produces. |
| `requires` | Item IDs and required counts. |
| `makes` | Number produced per batch, one by default. |
| `category` | Crafting book category. Defaults to Other. |
| `steps` | Optional array of ordered, read-only instructions for one batch. Only document mechanics that work in the game. |

Hold one ingredient in each hand and press `T`. Either order works; recipes such as the pot use two copies of the same ingredient. A hand holds one result, and any extras go in the bag. Recipes calling for more than two things do not run as a single hand combination.

The crafting book is a physical item. It lists ingredient counts, known intermediate recipes before the final combination, the number of batches and the result. `steps` can describe an authored sequence; selecting a recipe or reading its instructions never performs it or spends ingredients.
