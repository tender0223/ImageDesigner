using System.Collections.Generic;
using System.Drawing;

namespace ImageDesigner
{
    /// <summary>
    /// 基于整图快照的多级撤销/重做管理器。
    /// 内存上限：默认 40 级 / 512MB，超出时淘汰最旧快照（大图自动降低可用级数）。
    /// </summary>
    public class UndoManager
    {
        private readonly Stack<Bitmap> _undo = new Stack<Bitmap>();
        private readonly Stack<Bitmap> _redo = new Stack<Bitmap>();
        private long _undoBytes;
        private long _redoBytes;

        public int MaxSteps = 40;
        public long MaxBytes = 512L * 1024 * 1024;

        public int UndoDepth { get { return _undo.Count; } }
        public int RedoDepth { get { return _redo.Count; } }
        public bool CanUndo { get { return _undo.Count > 0; } }
        public bool CanRedo { get { return _redo.Count > 0; } }

        private static long BytesOf(Bitmap b) { return (long)b.Width * b.Height * 4; }

        /// <summary>破坏性操作前调用：传入当前图像的克隆，所有权移交本管理器。同时清空重做栈。</summary>
        public void Push(Bitmap snapshot)
        {
            _undo.Push(snapshot);
            _undoBytes += BytesOf(snapshot);
            ClearRedo();
            Trim(_undo, ref _undoBytes);
        }

        /// <summary>撤销：current 所有权移交重做栈，返回上一个快照。</summary>
        public Bitmap Undo(Bitmap current)
        {
            if (!CanUndo) return current;
            _redo.Push(current);
            _redoBytes += BytesOf(current);
            Trim(_redo, ref _redoBytes);
            Bitmap prev = _undo.Pop();
            _undoBytes -= BytesOf(prev);
            return prev;
        }

        /// <summary>重做：current 所有权移交撤销栈，返回下一个快照。</summary>
        public Bitmap Redo(Bitmap current)
        {
            if (!CanRedo) return current;
            _undo.Push(current);
            _undoBytes += BytesOf(current);
            Trim(_undo, ref _undoBytes);
            Bitmap next = _redo.Pop();
            _redoBytes -= BytesOf(next);
            return next;
        }

        /// <summary>超出级数/内存上限时淘汰最旧快照，但至少保留 1 级。</summary>
        private void Trim(Stack<Bitmap> stack, ref long bytes)
        {
            while ((stack.Count > MaxSteps || bytes > MaxBytes) && stack.Count > 1)
            {
                Bitmap old = stack.Pop();
                bytes -= BytesOf(old);
                old.Dispose();
            }
        }

        public void ClearRedo()
        {
            while (_redo.Count > 0)
            {
                Bitmap b = _redo.Pop();
                _redoBytes -= BytesOf(b);
                b.Dispose();
            }
        }

        public void Clear()
        {
            while (_undo.Count > 0)
            {
                Bitmap b = _undo.Pop();
                _undoBytes -= BytesOf(b);
                b.Dispose();
            }
            ClearRedo();
        }
    }
}
