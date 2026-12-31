# Changelog

Every release of this package, newest first. The release tool writes this file; it is not edited
by hand.

## 0.4.0 - 2026-12-31

### Breaking Changes

- bound the nodes a planning call creates ([#46](https://github.com/scmccart/Planter/pull/46))
- let the search revisit which condition it works on ([#53](https://github.com/scmccart/Planter/pull/53))
- search forward by default and let the host choose the search ([#57](https://github.com/scmccart/Planter/pull/57))
- let a model state limits that the planner trusts ([#59](https://github.com/scmccart/Planter/pull/59))
- let operators compare and change numbers ([#61](https://github.com/scmccart/Planter/pull/61))
- rename PlanT to Planter ([#65](https://github.com/scmccart/Planter/pull/65))

### Features

- add a search observer to the planner ([#37](https://github.com/scmccart/Planter/pull/37))
- make the default candidate ordering readable in .NET ([#51](https://github.com/scmccart/Planter/pull/51))
- publish the packages to nuget.org ([#63](https://github.com/scmccart/Planter/pull/63))

### Fixes

- try resolve candidates in a specified order ([#44](https://github.com/scmccart/Planter/pull/44))
- stop a doomed regress early ([#47](https://github.com/scmccart/Planter/pull/47))

## 0.3.0 - 2026-12-22

### Breaking Changes

- reject misleading symbols and keep strings on one line ([#28](https://github.com/scmccart/PlanT/pull/28))

### Features

- add the PlanT language, a text format for domains and problems ([#27](https://github.com/scmccart/PlanT/pull/27))

### Fixes

- fork every discharge and let protected conditions join the walk ([#26](https://github.com/scmccart/PlanT/pull/26))

## 0.2.0 - 2026-10-22

### Features

- reuse one regressed step to discharge every condition it achieves ([#13](https://github.com/scmccart/PlanT/pull/13))
- complete the clobber check with disequality constraints ([#16](https://github.com/scmccart/PlanT/pull/16))
