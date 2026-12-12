namespace StickyTodo.Models;

// 상태 순환: Waiting(대기) -> InProgress(작업중) -> Done(종료) -> Hold(홀드) -> Waiting
// v2.7: Hold 추가 (멈춰 둔 일, 빨강). 안 끝난 일이라 다음 날로 계속 이어짐. v2.6까지: 종료 -> 대기
// 순서를 바꾸지 말 것 (저장 파일엔 이름으로 써서 상관없지만 새 값은 항상 끝에)
public enum TodoStatus
{
    Waiting,
    InProgress,
    Done,
    Hold
}
