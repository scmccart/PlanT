# Changelog

Every release of this package, newest first. The release tool writes this file; it is not edited
by hand.

## 0.4.0 - 2026-12-25

### Features

- add a search observer to the planner ([#37](https://github.com/scmccart/PlanT/pull/37))

## 0.3.0 - 2026-12-22

### Breaking Changes

- reject misleading symbols and keep strings on one line ([#28](https://github.com/scmccart/PlanT/pull/28))

### Features

- port PlanT to TypeScript (epic 17) ([#20](https://github.com/scmccart/PlanT/pull/20))
- add the PlanT language, a text format for domains and problems ([#27](https://github.com/scmccart/PlanT/pull/27))

### Fixes

- fork every discharge and let protected conditions join the walk ([#26](https://github.com/scmccart/PlanT/pull/26))

## 0.2.0 - 2026-10-22

### Features

- reuse one regressed step to discharge every condition it achieves ([#13](https://github.com/scmccart/PlanT/pull/13))
- complete the clobber check with disequality constraints ([#16](https://github.com/scmccart/PlanT/pull/16))
