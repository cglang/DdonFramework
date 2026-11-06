using System;

namespace Ddon.VitrinPLC.Abstractions
{
    public enum PlcFailureKind
    {
        /// <summary>协议/配置类错误（地址越界、DB 不存在等），只需隔离该区域，无需重连。</summary>
        Configuration = 0,

        /// <summary>链路类错误（掉线、连接被拒绝、收发失败），需要断开并重连。</summary>
        Connection = 1,

        /// <summary>无法判断，按区域级错误处理。</summary>
        Unknown = 2
    }

    /// <summary>
    /// 可选能力：协议层能把异常归类为"链路问题"还是"配置问题"。
    /// 实现后，同步引擎可对链路问题做重连、对配置问题只隔离区域。
    /// </summary>
    public interface IPlcFailureClassifier
    {
        PlcFailureKind Classify(Exception exception);
    }
}
