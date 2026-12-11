# Fixture angular-ts

Read-only oracle for Angular support in the `frontend-ts` analyzer (run 20261211-react-angular-support).
It is a small Angular app: two TypeScript components (one standalone with `templateUrl`, one with an
inline template) and one `.html` template. Nothing is installed: `@angular/core`, `@angular/common`
and `rxjs` are only listed in `package.json`. Paths are repo-relative.
Verified against a real scan (isolated and `--in-process` give the same snapshot).

## Files

| Path | Language | Analyzed |
| --- | --- | --- |
| `src/app/app.component.ts` | typescript | yes |
| `src/app/child/child.component.ts` | typescript | yes |
| `src/app/app.component.html` | angular-template (`.html` is a built-in extension) | yes (template only) |
| `package.json` | config | not analyzed |

The analyzer claims `angular-template` files only when the same scan also holds a TypeScript or Vue
file; a plain-`.html` repository stays untouched.

## Expected nodes of `frontend-ts`

File nodes: `file::src/app/app.component.ts` and `file::src/app/child/child.component.ts`
(facet `core.language=typescript`), `file::src/app/app.component.html`
(facet `core.language=angular-template`).

Component classes (kind `type`, `ts.kind=class`) with Angular facets from the `@Component` decorator:

| Id | Facets |
| --- | --- |
| `ts::src/app/app.component.ts#AppComponent` | `angular.component=true`, `angular.selector=app-root`, `angular.standalone=true` |
| `ts::src/app/child/child.component.ts#ChildComponent` | `angular.component=true`, `angular.selector=app-child`, `angular.standalone=true` |

Members: fields `AppComponent.title` and `ChildComponent.selected` (`ts.kind=property`);
methods `AppComponent.onChildPicked` and `ChildComponent.select` (kind `callable`, `ts.kind=method`).

External: `ext::npm:@angular/core`.

## Expected edges of `frontend-ts`

`declares` (Exact): each file declares its class; each class declares its members.

`depends_on` (Exact):

- `file::src/app/app.component.ts` → `ext::npm:@angular/core`, `file::src/app/child/child.component.ts`
- `file::src/app/child/child.component.ts` → `ext::npm:@angular/core`
- `ts::src/app/app.component.ts#AppComponent` → `file::src/app/app.component.html` (the `templateUrl` of `AppComponent`)

`references` (Exact, facet `angular.imports=true`):

- `ts::src/app/app.component.ts#AppComponent` → `ts::src/app/child/child.component.ts#ChildComponent`
  (`ChildComponent` in the standalone `imports` array; the `<app-child>` tag in the template matches
  the same target, and the edge is emitted once)

`calls` (Exact, facet `angular.event=click`): template event bindings `(click)="method()"`.

- `ts::src/app/app.component.ts#AppComponent` → `ts::src/app/app.component.ts#AppComponent.onChildPicked`
  (from `<app-child (click)="onChildPicked()">` in the external template)
- `ts::src/app/child/child.component.ts#ChildComponent` → `ts::src/app/child/child.component.ts#ChildComponent.select`
  (from `(click)="select()"` in the inline template)

## Expected diagnostics

None from `frontend-ts` in this fixture. A `templateUrl` that does not resolve to a file of the
repository gives the diagnostic `frontend.angular-template-missing` instead of the `depends_on`
edge (not exercised by this fixture; covered by tests). Interpolation (`{{ title }}`) gives no edge.
