# memspike —— 内存优化可行性验证

一次性验证程序，用来回答一个问题：**逐进程 `EmptyWorkingSet` 到底要不要管理员权限？**

## 为什么要有它

功能方案里最核心的设计决定（默认走"免提权、只清用户勾选的进程"）建立在一个假设上：
同用户下的普通进程，不做任何提权就能被 `EmptyWorkingSet` 清掉工作集。
这个假设如果错了，整个 T1 方案作废，只能退回到 PCL 那种"全系统 + UAC"的路子。

所以先测，再设计。

## 它做什么

父进程 fork 一个自己（`--child`），子进程吃 512 MB 并真实触页；然后父进程**不提权**调用
`EmptyWorkingSet(child)`，记录工作集和系统可用内存的变化曲线。全程不碰任何用户进程。

顺带测一次 `NtSetSystemInformation(SystemMemoryListInformation=80, MemoryPurgeLowPriorityStandbyList=5)`，
确认全局命令的权限边界。

最后做一次**零副作用**的权限普查：只 `OpenProcess` 试权限，不执行任何操作。

## 怎么跑

```
dotnet build -c Release
bin/Release/net10.0/memspike.exe
```

实测结果见 `../docs/evidence/spike-emptyworkingset-20261206.txt`。
