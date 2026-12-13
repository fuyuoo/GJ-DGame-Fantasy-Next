using System;
using DGame;
using GameProto;

namespace GameLogic
{
    /// <summary>
    /// 订单 ID → 订单卡顾客角色：订单表的 <c>SpineResId</c> 引用订单角色表。只读客户端配置，不进入共享规则、存档和指令。
    /// 受控测试的虚构订单不在正式订单表里，测试经 <see cref="UseTestRoles"/> 给出独立的角色映射。
    /// </summary>
    public static class MergeOrderRoles
    {
        private static Func<int, MergeOrderRoleConfig> s_testRoles;

        /// <summary>订单的角色。订单或角色不在表里时记错误日志（订单 ID、角色 ID、表名）并返回 null。</summary>
        public static MergeOrderRoleConfig Of(int orderId)
        {
            var role = s_testRoles?.Invoke(orderId);
            if (role != null)
                return role;

            if (!TbMergeOrderConfig.TryGetValue(orderId, out var order))
            {
                DLogger.Error($"订单 {orderId} 不在订单表（TbMergeOrderConfig），订单卡不显示角色");
                return null;
            }
            if (!TbMergeOrderRoleConfig.TryGetValue(order.SpineResId, out role))
                DLogger.Error($"订单 {orderId} 的 SpineResId={order.SpineResId} 不在订单角色表（TbMergeOrderRoleConfig），订单卡不显示角色");
            return role;
        }

        /// <summary>测试用：先按 <paramref name="roles"/> 查，它返回 null 的订单再查正式表；传 null 撤销。生产代码不调用。</summary>
        public static void UseTestRoles(Func<int, MergeOrderRoleConfig> roles) => s_testRoles = roles;
    }
}
