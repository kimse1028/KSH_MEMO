namespace StickyTodo.Models;

// 상태 순환: Waiting(대기) -> InProgress(작업중) -> Done(종료) -> Waiting
public enum TodoStatus
{
    Waiting,
    InProgress,
    Done
}
