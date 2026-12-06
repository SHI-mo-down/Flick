# codex 提示词索引

所有交给 codex 的任务提示词都放这个目录，不散放在项目根。

| 文件 | 任务 id | 交付物 | 完成判定 |
| --- | --- | --- | --- |
| `01-style-mockups.md` | `style-mockups-v1` | `design/mockups/*.html`、`design/compare.html`、`docs/04-codex-交付报告.md` | `docs/trigger/style-mockups-v1.done.json` |
| `02-swiss-v2-blocks.md` | `swiss-v2` | `design/d-swiss-v2/*.html`、`docs/05-codex-交付报告-方块版.md` | `docs/trigger/swiss-v2.done.json` |
| `03-claude-rail.md` | `claude-rail-v3` | `design/claude-rail/*.html`、`docs/06-codex-交付报告-Claude轨.md` | `docs/trigger/claude-rail-v3.done.json` |
| `04-rail-v4.md` | `rail-v4` | `design/rail-v4/*.html`、`docs/07-codex-交付报告-极简竖轨.md` | `docs/trigger/rail-v4.done.json` |

## 约定

- 提示词最后必须写死完成判定命令，且只认 `TRIGGER_FIRED`。
- 哨兵文件只能由 `scripts/qa/fire.mjs` 在全部检查通过后生成，**禁止手写**。
- 运行方式：

```
codex exec -C <项目目录> --skip-git-repo-check --trust -s danger-full-access \
  --color never -o docs/tmp/codex-final-NN.txt < docs/codex-prompts/NN-xxx.md \
  > docs/tmp/build-NN.log 2>&1
```
