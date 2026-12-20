using System;
using System.Reflection;
using System.Reflection.Emit;

namespace MechanicusVr.Core
{
    // Input stack is the array, subscript and template at the verified allocation
    // site. A null candidate falls through to the original call. Either way the
    // original array store and every subsequent game operation still execute.
    internal static class CursorBranch
    {
        public static Label Emit(ILGenerator il, Type material, MethodInfo candidate, Action<OpCode,object> emit)
        {
            var array = il.DeclareLocal(material.MakeArrayType());
            var index = il.DeclareLocal(typeof(int));
            var source = il.DeclareLocal(material);
            var store = il.DefineLabel();
            emit(OpCodes.Stloc,source);
            emit(OpCodes.Stloc,index);
            emit(OpCodes.Stloc,array);
            emit(OpCodes.Ldloc,array);
            emit(OpCodes.Ldloc,index);
            emit(OpCodes.Ldloc,array);
            emit(OpCodes.Ldloc,index);
            emit(OpCodes.Ldloc,source);
            emit(OpCodes.Call,candidate);
            emit(OpCodes.Dup,null);
            emit(OpCodes.Brtrue,store);
            emit(OpCodes.Pop,null);
            emit(OpCodes.Ldloc,source);
            return store;
        }
    }
}
