# Live fixes 1: decisions after the first live run (Navisworks Manage 2024, API 21.0.0.0)

## Comments (`Comment.CreationDate`)
The live log showed `Method not found: 'System.Nullable`1<System.DateTime> ...Comment.get_CreationDate()'`, once per result, and no comment could be read. The real type is probably `DateTime`, but that is not verified, so `Body`, `Author` and `CreationDate` are read **by name** (`Pure/LooseMember.cs`): both `DateTime` and `DateTime?` work. A missing author or date leaves only that field empty. If the text itself cannot be read, `get_clash_results` returns `commentsError` instead of `comments` (never an empty list), the report says so in the comments column, and the `comment_clash` preview shows "comments cannot be read". Each missing member is logged once (also for the other optional clash members). The stub no longer declares `CreationDate`.

`comment_clash` still copies the existing comments before adding one, and fails rather than dropping them if it cannot.

## Unknown arguments
Every Navisworks tool now refuses them with -32602 and names the expected ones. One place (`Pure/ArgumentCheck.cs`, called by `NavisworksBackend`), driven by each tool's own schema, including condition objects and OR groups. The server's own tools already refused them.

## `categories` on get_item_properties
Category display names, any case. `total`, `limit` and `offset` count the filtered properties; `revit` is found from all of them. An empty list is refused.

## UniqueId
On a real NWC the element's id is category `Element Properties`, property `UniqueId`. It is now the first rule. Categories such as `WallType` also hold a `UniqueId`, which is the type's: only the listed categories are ever read.

## group_by_element
On `get_clash_results` (key `pairs`, paged by pair) and `clash_between` (`pairs`, at most `results`; `resultIds` unchanged). The element of a side is the first item, from the clashing one upwards, that carries a Revit id. Key: element id (else UniqueId) plus source file (`Item/Source File`, else the model's source file, else the model position); without a Revit id, the clashing item's own id. A pair is the same in either order. Pairs are sorted deepest first. `level` follows the grouping rules of `group_clashes`. Reading is bounded: when the time runs out, `complete: false` and `resultsExamined` say how much the pairs cover.

## Colours
`clash_to_revit` uses pure red `#FF0000` for item 1 and pure green `#00FF00` for item 2, as Clash Detective shows the two sides. (Navisworks lets the user change its highlight colours; we do not read that setting.)
