namespace TheShedding.Characters
{
    /// <summary>소유자의 게임플레이 요청을 서버 판정으로 연결한다. 이동은 소유자 권위.</summary>
    public interface ICharacterCommands
    {
        // 상호작용 대상은 클라가 조준 Raycast로 고르고, 서버는 대상과의 거리만 재검증한다.
        void Interact(IInteractable target);
        void Skill();
        void Attack();
        void UseHealItem();
        void DropItem();
        void SetSitting(bool sitting);
        void SetLying(bool lying);
    }
}
